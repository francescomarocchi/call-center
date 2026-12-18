# Call Center API (C#)

First vertical slice of the contact-center engine: cases, citizens, phone numbers, insurances,
operators and the operator's daily extension.

This is a **standalone service in this repository**. It does not modify or depend on
`mycarsafe-ng-be`. It reuses the organisation's conventions (Cognito JWT validation as in
the CRM API, MySQL, minimal APIs) but its lifecycle is independent.

## Stack

- .NET 10, ASP.NET Core minimal APIs, vertical slices (`Features/<UseCase>`)
- each feature owns its `Domain/` and `Infrastructure/` folders; cross-cutting technical
  concerns live in `Features/Shared/`
- EF Core 9 + Pomelo MySQL
- JWT bearer validation for Cognito (solution a: the frontend logs in through the existing
  Auth API, this API only validates the token)
- xUnit tests for domain validation, Call Control parsing, status mapping, XAPI matching and prompts

```text
src/CallCenter.Contracts/   shared contracts: PBX event/command envelopes, realtime
                            message names/versions, shared limits and UTC serialization
src/CallCenter.Realtime/    IRealtimePublisher port + in-process WebSocket adapter
                            (local dev adapter; swappable for managed AWS notifications)
src/CallCenter.PbxEdge/     3CX edge: OAuth token, Call Control WS connection/reconnect,
                            TelephonyGateway, ActiveCalls monitor, XAPI queue services,
                            IncomingCallRouter, IncomingCallRegistry, CallWaitingRegistry,
                            InboundCallTracker, OutboundCallService, ActiveCallHangupService,
                            OperatorWorkState
src/CallCenter.Core/        web host + Features/ vertical slices (APIs, persistence,
                            business routing/prompts, port implementations, realtime hub)
  Features/
    Auth/           Domain/ + Infrastructure/
    Cases/          Domain/
    Calls/          Domain/ + Infrastructure/ (call ledger, PBX store adapter, CDR)
    Insurances/     Domain/
    Prompts/        Domain/ + Infrastructure/
    Telephony/      Domain/ + Infrastructure/ (RoutingResolver policy, query endpoints)
    Shared/         Domain/ + Infrastructure/ (persistence, realtime hub, seed)
  Program.cs
  appsettings.json
```

Dependency direction: `Core -> PbxEdge -> Realtime -> Contracts`, `Core -> Realtime`,
`Core -> Contracts`, `PbxEdge -> Contracts`.

`PbxEdge` holds the only 3CX credential/token/socket owner and the live-call
orchestration. It reaches core business state only through ports defined in the
edge: `IPbxCallStore` (call ledger persistence), `IPbxRoutingResolver` (routing
policy), `IPbxRuntimeSettings` (wrap-up policy) and `IPbxEventSink` (Call Control
events/status). `Core` owns EF Core/MySQL, routing policy, prompts, settings and
implements those ports. Business services emit realtime events through
`IRealtimePublisher` instead of touching sockets directly.

Cross-instance state (incoming-call registry, call-waiting notices, pending
prompts, operator presence, wrap-up lock, runtime settings cache) is stored via
`ISharedStateStore` (`CallCenter.Contracts`). Production registers the
MySQL-backed `MySqlSharedStateStore` (table `shared_state`, logical TTL);
`InMemorySharedStateStore` is used by tests and single-process development.
Swapping to Redis means implementing `ISharedStateStore` and changing one
registration.

### Serverless / remote-edge preparation flags

Defaults keep the single-host deployment unchanged. Set these for a split
deployment without changing code:

| Setting | Default | Effect |
|---|---|---|
| `Telephony:HostEdgeInProcess` (`PBX_EDGE_HOST_IN_PROCESS`) | `true` | Starts `ThreeCxConnector` + `ActiveCallsMonitor` hosted services in this process. Set false when running the edge separately. |
| `Realtime:EnableLocalWebSocket` (`REALTIME_ENABLE_LOCAL_WS`) | `true` | Maps local `/ws` `RealtimeHub`. Set false when using a managed notification transport (REST snapshot/presence endpoints remain available). |
| `Database:ApplyMigrationsOnStartup` (`DB_APPLY_MIGRATIONS_ON_STARTUP`) | `true` | Runs EF migrations on boot. Set false when migrations are a deploy job. |
| `Prompt:RunExpirySweepInHost` (`PROMPT_EXPIRY_SWEEP_IN_HOST`) | `true` | Runs the in-process prompt expiry sweep. Set false when a scheduler calls `POST /api/prompts/expire`. |
| `CdrIngestion:RunInHost` (`CDR_INGESTION_RUN_IN_HOST`) | `true` | Runs the 2-minute CDR poll loop. Set false when a cloud scheduler calls `POST /api/cdr/ingest`. |

Realtime/presence transport prep:
- `GET /api/me/realtime-snapshot` returns the initial message list over REST.
- Presence is server-side only: `IOperatorPresence` is written by the transport
  adapter lifecycle (local `RealtimeHub` connect/disconnect today; managed
  notification connect/disconnect hooks later), never by a browser heartbeat.
- Frontend runtime config (`public/runtime-config.js`) supports `apiBaseUrl`,
  `authApiBaseUrl`, `realtimeTransport` and `realtimeUrl`.
- `src/app/realtime/realtime.ts` exposes `registerRealtimeTransport(name, factory)`;
  the default `websocket` transport preserves current behavior.

## Run with Docker Compose (recommended)

From the repository root:

```bash
docker compose up --build
```

| Service | URL |
|---|---|
| Operator UI | http://localhost:5173 |
| API | http://localhost:8080 |
| OpenAPI document | http://localhost:8080/openapi/v1.json |
| MySQL | `localhost:3307`, database `callcenter`, user `callcenter` |

Migrations and seed run automatically on startup (`Seed:Enabled=true`).
The seed creates three insurances, the dev operator, demo cases with structured
addresses/coordinates and three demo carbodyshops with future slots and
insurance links.

### Operator scoping

Cases, calls and routing are strictly scoped to the operator's active insurance.
An operator who works for more than one company switches the active company with
`PUT /api/me/company { "insuranceCode": "GENERALI" }`; the extension is unchanged
and the case list reloads for the new company.

When the PBX sends the list of extensions it can route to, the resolver only picks
an available operator whose extension is in that list.

### Dev auth (default)

`AUTH_MODE=Dev` and `VITE_AUTH_MODE=dev`. No login screen: the API trusts the
`X-Dev-User` header (default subject `dev-operator`). The seeded operator is
Giulia Ferri, AXA, extension `201`.

To test a second operator:

1. In the UI, press “Esci” and reload (dev mode reuses the same subject, so use curl):
   ```bash
   curl -H 'X-Dev-User: paolo-dev' \
     -H 'Content-Type: application/json' \
     -d '{"insuranceCode":"GENERALI","extension":"305"}' \
     http://localhost:8080/api/me/activate
   ```
2. `GET /api/cases` with that header returns only GENERALI cases.

### Cognito auth (solution a)

The browser logs in through the **existing Auth API**; this service validates the
resulting Cognito access token.

```bash
AUTH_MODE=Cognito \
VITE_AUTH_MODE=cognito \
VITE_AUTH_API_URL=https://<auth-api-host> \
docker compose up --build
```

The Vite dev server proxies `/auth-api/*` to `<auth-api-host>/api/auth/*` (same-origin,
so cookies and CORS are not an issue), and the frontend sends the returned token as
`Authorization: Bearer`.

Backend validation settings (`appsettings.json` → `Cognito`):

- `Authority`: `https://cognito-idp.eu-west-1.amazonaws.com/eu-west-1_LdVIIgrJu` (dev pool)
- issuer validated, audience **not** validated (Cognito access tokens use `client_id`)
- role claim: `cognito:groups`

The Auth API URL is not committed in the CRM repository; it must be provided as
`VITE_AUTH_API_URL`.

## Local development (without Docker for the API)

```bash
docker compose up -d db          # MySQL on 3307
cd backend
dotnet run --project src/CallCenter.Core
```

Then, from the repository root: `npm run dev:web` (Vite proxies `/api` to 8080).
`npm run dev` does both (Vite + `dotnet run`), but the database must already be up.

## Telephony (C# Call Control) and realtime

The API connects to 3CX itself:

- OAuth client-credentials token (`/connect/token`), cached and refreshed per connect;
- one persistent `wss://{host}/callcontrol/ws` listener (single active instance, single token issuer);
- participant upsert/remove events, request/response correlation by `RequestID`;
- incoming calls on the service-principal DN (`a21` by default): read the participant,
  match the caller DID, resolve case → operator → current extension, then `routeto`;
- outbound calls from the case detail: `makecall` from the operator's current extension,
  a dedicated socket for the call, and the shared `ActiveCallsMonitor` snapshot for
  ringing/active/ended (`/callcontrol` remains the fallback when the snapshot is stale);
- every real call is stored in `call_records` (direction, status, answered/ended,
  duration, operator, extension);
- the operator receives `incoming-call`, `call-state`, `call-ended` and
  `telephony-status` messages on `/ws`; unmatched calls produce a `routing-alert`
  broadcast.

The browser WebSocket is authenticated with the same identity as REST:
Cognito via `?access_token=…` (PoC) or, in dev mode, `?devUser=…`.
The connection is per operator; events for one operator are not broadcast to others.

Configuration (environment variables, mapped in `docker-compose.yml`):

| Variable | Meaning |
|---|---|
| `TELEPHONY_ENABLED` | `true` to start the connector |
| `PBX_HOST`, `PBX_CLIENT_ID`, `PBX_CLIENT_SECRET`, `PBX_SCOPE` | 3CX OAuth |
| `PBX_APP_DN` | DN that receives incoming calls; defaults to the client id (`a21`) |
| `PBX_INCOMING_DID` | only calls to this DID are routed; empty = all |
| `PBX_FALLBACK_EXTENSION` | optional extension used when no operator resolves |
| `PBX_OUTBOUND_DEVICE` | optional substring (device id/user agent) to prioritize a registered outbound device |
| `PBX_OUTBOUND_DEVICE_FALLBACK_MS` | per-device no-leg grace before trying the next registered device (default `3000`, clamped 500–15000) |

**Only one process may connect to 3CX with the same client id**: 3CX invalidates the
previous token.

Inspect the telephony state and the routing decision for a number without placing a call:

```bash
curl http://localhost:8080/api/telephony/status
curl 'http://localhost:8080/api/telephony/resolve?phone=%2B393466932939'
```

The second endpoint returns `CASE_OWNER`, `INSURANCE_POOL`, `NO_OPERATOR`, `NO_CASE`
or `NO_CALLER_ID`, with the operator and extension that would be used. When several
open cases match the same phone number, the resolver evaluates all of them and picks
one whose owner or insurance pool has an online operator with no active call.
Unassigned cases are offered to the insurance pool for inbound routing, so a single
new case can be taken by the operator who receives the call; if the insurance has no
available operator the call goes to the fallback path.



## PBX prompt API (`POST /api/prompts`)

The endpoint the PBX queue/script calls. It is **not a blocking consent call
anymore**: the backend resolves the operator and returns the extension
immediately, so the PBX can route the call and the phone starts ringing.

The PBX-side Call Flow Designer script that calls this endpoint is checked in at
[`pbx/SimpleRoute.cs`](pbx/SimpleRoute.cs); see [`pbx/README.md`](pbx/README.md)
for its configuration and deployment.

Flow:

1. The script sends `meta.caller` and the registered extensions it would accept.
2. The backend resolves `caller → open matching cases → available operator`.
   For each case it checks the owner, then the insurance pool; an unassigned case
   is offered to the pool and assigned to the operator who receives the call. An
   operator is available only when active, with a current extension, an open
   browser session and no active call. Owners win; otherwise the least recently
   called operator is chosen.
3. The endpoint creates the inbound call record, starts the tracker and returns
   `200 { ok: true, answer: "<ext>", caseId, selectionPending }` immediately.
   The script routes the call to that extension.
4. If exactly **one** open case matches, it is attached to the call automatically
   (`caseId` is returned). If **several** cases match, the call is still routed
   immediately (`caseId` is null) and the operator receives the existing case
   selector (`meta.purpose = "select-case"`). The HTTP response does not wait for
   that choice: selecting a case attaches it to the live call, “Nessuna pratica”
   leaves the call without a case, and “Chiudi” only closes the selector.
5. If no case or no available operator can be resolved, the endpoint keeps the
   old non-2xx response so the script falls back to its queue.
6. The `options` sent by the script are only a guard: the target extension must
   be among them, because the script validates the answer locally. They are no
   longer shown to the operator.
7. If the case owner is busy and the call is handled by another operator or by
   the fallback queue, the owner receives a `call-waiting` WebSocket notice with
   the caller, case, time and destination. The call is not held and its routing
   is unchanged: if another operator is available it goes there, otherwise the
   script falls back to `805`. The PBX script needs no change. The notice is
   kept in memory until the operator dismisses it (or for four hours) and is
   replayed on reconnect. `PROMPT_FALLBACK_QUEUE_DN` must match
   `FallbackQueueDN` in the script (`805`).

```bash
curl -X POST http://localhost:8080/api/prompts \
  -H 'Content-Type: application/json' \
  -H 'X-Api-Token: <PROMPT_API_TOKEN>' \
  -d '{
    "title": "Chiamata in ingresso",
    "question": "Da +393466932939. A quale interno inoltro?",
    "options": ["201", "202"],
    "meta": { "callId": "abc", "caller": "+393466932939", "dn": "a21" }
  }'
```

Responses:

- `200 { ok: true, requestId, answer, caseId, status: "answered", selectionPending, at, latencyMs }`
  — the script routes the call to `answer`
- `409` `NO_CASE` or `NO_OPERATOR`
- `503` target operator offline
- `401` when `PROMPT_API_TOKEN` is set and `X-Api-Token` / `Bearer` is wrong

Realtime protocol:

- server → target browser over `/ws`: `operator-prompt` (only when several
  cases match), then `operator-prompt-closed`; busy owner receives
  `call-waiting` with `call` details, then `call-waiting-closed` after dismissal
- browser → server commands are REST POSTs (no longer socket commands):
  - `POST /api/prompts/{requestId}/answer` with
    `{ "value": "201", "caseId": 42 }` (`caseId` optional; omit for
    “Nessuna pratica”, or use `"value": "__decline__"` for “Chiudi”)
  - `POST /api/me/call-waiting/{id}/dismiss`
- legacy WS commands (`operator-prompt-answer`, `dismiss-call-waiting`,
  `dismiss-call`) are still accepted by the compatibility command handler
- server → answering browser: `operator-prompt-result`/`operator-prompt-closed`,
  then `call-case-linked` when a case was attached

`RealtimeHub` is transport-only and lives in `CallCenter.Realtime`; it resolves
the operator snapshot through `IRealtimeSessionSource` and dispatches commands
through `IRealtimeCommandHandler`, both implemented in `CallCenter.Core`.

Pending prompts live in the shared state store. `PromptExpiryService` sweeps
overdue prompts locally; `POST /api/prompts/expire` exposes the same atomic
sweep for a scheduled Lambda/EventBridge trigger. Answer side effects (such as
linking the selected case to the live call) run through
`IPromptCompletionHandler` on the instance that handled the answer, so they do
not depend on the originating request or instance.

`meta.caller`, `extension`, `purpose`, `recordId`, `interactionId` and the full
`cases` array are added by the backend. Unanswered prompts are re-sent only to
the target operator on reconnect.

No PBX script change is required: the endpoint still returns one of the offered
extensions in `answer`, and a non-2xx response already triggers its 805
fallback.

The backend sends the `incoming-call` message with `reason: "AUTO_ROUTE"` (or
`"AUTO_ROUTE_CASE"` when the single case was attached) as soon as it returns the
extension. The UI uses it as the "busy" state and disables assign/release, call
and extension change. If the operator later selects a case from the multi-case
selector, the backend sends `call-case-linked` and the UI opens that case. When
the operator clicks **Ho finito**, the browser sends `dismiss-call`; the backend
removes the pending notification and broadcasts `call-dismissed` to all tabs.

The endpoint creates the inbound `call_records` row immediately and starts
`InboundCallTracker`, before the PBX routes the call. Both inbound and outbound
tracking read the shared **`ActiveCallsMonitor`** snapshot of
`/xapi/v1/ActiveCalls` (Call Control participant queries only see the application
DN on this PBX): `Dialing → Ringing → Active/Held → Ended`, with the 3CX call id
and conversation duration. The monitor polls once per second only while a tracker
is alive and stops when the last call ends; participant events wake it
immediately. If the snapshot is stale, trackers fall back to
`/callcontrol/{extension}/participants` (inbound) or the call socket (outbound).
The busy state clears automatically when the call disappears. If no active call
involving the operator appears within 20 seconds, the record is marked `Failed`.

The UI localises the states: `Dialing → Composizione`, `Ringing → Squillo`,
`Active → In corso`, `Held → In attesa`, `Ended → Terminata`.

Outbound calls clear the busy state automatically on `call-ended`. Inbound
auto-routed calls expose:

- **Rifiuta** while ringing / **Termina** while active: both call
  `POST /api/calls/hangup { kind: "inbound", id: "<interactionId>", mode }`.
  The backend queries the operator's extension participants and sends the 3CX
  `drop` command. If no leg is found the call is considered already ended; if
  3CX refuses the drop (e.g. `403`) the endpoint returns `409` and the busy
  state is kept.
- **Ho finito**: manual unlock when the operator hung up on the phone (the
  tracker keeps updating the ledger either way).

For outbound calls the same endpoint uses `{ kind: "outbound", id: "<recordId>" }`
and updates the call record to `Ended`.

While an inbound call is ringing or active, the operator can open a case whose
phone matches the caller and press **Collega chiamata** in the case header.
`PUT /api/calls/{id}/case { "caseId": 42 }` attaches the live record. The case
must be open, belong to the operator's insurance and match the caller number;
an unassigned case is taken by the operator. If the call is already linked to
another matching case, the same action becomes **Cambia pratica**. The case call
list refreshes over `/ws` (`call-case-linked`), and the current call view
exposes `recordId` so the UI only offers the action for the actual live row.

Caveat: dropping a call leg that was already routed to a normal extension may
end the caller or make the Call Script fall back to 805, depending on 3CX. Test
it on a live call; a `403` means the service principal/device does not allow
direct control.

`PBX_AUTOROUTE=false` must stay set so the C# Call Control listener does not
route in parallel.

## Routing ownership

- `PBX_AUTOROUTE=true`: the C# Call Control listener resolves incoming calls and
  routes them itself with `routeto`.
- `PBX_AUTOROUTE=false`: the listener does not route. The 3CX queue/script owns
  routing and calls `POST /api/prompts` for the routing decision; the endpoint
  returns the extension immediately and only uses the popup to pick a case when
  several match.

The queue configuration, prompts and fallback remain in 3CX.

### Queue-delivered calls (live blue banner)

When a call is in queue `805`, 3CX delivers it directly to the agent; it does
not call `POST /api/prompts` again. To show the live blue banner for that call:

1. In 3CX Admin → Integrations → API, edit the API client and add the operator
   extensions (`201`, `202`, …) to **Additional extensions to monitor**.
2. The Call Control WebSocket then emits participant events for those DNs.
   `IncomingCallRouter` resolves the extension to the current operator, ignores
   outbound calls and internal calls without a DID/waiting notice, creates or
   reuses the live `call_records` row, and sends `incoming-call` with
   `reason: "QUEUE_CALL"`.
3. If the same operator had the orange `call-waiting` notice, it is closed and
   replaced by the blue banner. If another agent answers the queue call, the
   busy owner keeps the informational orange notice.
4. `InboundCallTracker` then follows the call through the shared `ActiveCalls`
   snapshot, so the normal `call-state`, `call-ended` and wrap-up flow applies.

The operator extensions must be listed in the 3CX API integration; without that
the PBX sends no participant events for them and only the orange notice exists.

### Operator pause

`PUT /api/me/pause { "paused": true }` sets `operators.is_paused`. The routing
resolver excludes paused operators, so `/api/prompts` and `PBX_AUTOROUTE` skip
them and the call goes to another operator or queue `805`.

For queue-delivered calls, `QueueStatusService` also calls 3CX XAPI:

```text
PATCH /xapi/v1/Users({id})  { "QueueStatus": "LoggedOut" }
```

and `LoggedIn` on resume. This is a best-effort operation: if the API client
lacks permission or the PBX rejects the patch, the app pause still protects
backend-routed calls but 3CX queue calls may keep arriving. The UI shows a
warning in that case. Pause is allowed during an active call; the call in
progress is not touched.

### After-call work (wrap-up)

The **Tempo per il riepilogo** setting in `#/settings` (API field
`wrapUpSeconds`, seeded from `WRAP_UP_SECONDS`, default `120`) keeps the operator
out of backend routing after a call ends, so a new `/api/prompts` call is not
assigned while the wrap-up dialog is open. Submitting the wrap-up releases the
lock immediately; changing the setting applies to the next call without a
restart. The 3CX queue has its own fixed **Wrap-Up Time**; configure it to the
same value for queue-delivered calls. 3CX does not support a variable wrap-up
time — to take longer, the agent must log out of the queue or change status.

Maximum attempts is also a global runtime setting (`default_max_attempts`, exposed
as `defaultMaxAttempts` in `/api/me`). `cases` stores only `attempt_count`; the
limit is evaluated at wrap-up and before an outbound call, so changing the setting
applies to all cases, including existing ones. The per-case `cases.max_attempts`
column was removed by the `RemoveCaseMaxAttempts` migration.

## Post-call CDR history

`CdrIngestionService` runs after the call, never for live display. It backs up
the last 24 hours on startup and then re-reads an overlapping window every
2 minutes (`CDR_INGESTION_*`). It groups CDR segments by
`MainCallHistoryId`/`CallHistoryId` and matches them to `call_records` by:

1. the full `chid` passed by the PBX script (`three_cx_history_id`);
2. the numeric call id (`three_cx_call_id`, the UUID tail) when no chid;
3. caller number + direction + a tight time window as a last resort.

Each logical call gets `disposition` (`Answered`, `Rejected`, `Busy`, `Missed`,
`Abandoned`, `Voicemail`, `Failed`), queue/ring/talk seconds, termination reason
and the detailed `call_segments` rows. The ingest only enriches records the BFF
already created; it never invents records for arbitrary PBX traffic. Unrouted
prompt attempts are recorded by `PostPrompt` when the script calls
`/api/prompts`; ambiguous phone matches stay unlinked.

`ReportCallLogData` has no `chid` parameter: the service fetches a UTC window and
matches locally. Enabling CDR TCP push would remove the periodic report pull;
the ingestion service is the only remaining scheduled job.

## Endpoints

All endpoints require an authenticated principal.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/me` | Operator profile, current extension, insurance. `404` if not activated |
| GET | `/api/me/realtime-snapshot` | REST snapshot of initial realtime messages (for managed transports/resync) |
| POST | `/api/me/activate` | First login: link subject to insurance + set extension |
| PUT | `/api/me/company` | Switch the active insurance company |
| PUT | `/api/me/extension` | Change today's extension (history is kept) |
| PUT | `/api/me/pause` | Pause/resume the operator and 3CX queue availability |
| POST | `/api/me/call-waiting/{id}/dismiss` | Dismiss a busy-owner call-waiting notice |
| POST | `/api/prompts/{requestId}/answer` | Answer an operator prompt (`value`, optional `caseId`) |
| POST | `/api/prompts/expire` | Close overdue prompts (scheduler/Lambda entrypoint, prompt token) |
| POST | `/api/cdr/ingest` | Run one CDR ingest pass (scheduler/Lambda entrypoint, prompt token) |
| GET | `/api/insurances` | Active insurances for the activation form |
| GET | `/api/cases` | Cases of the operator's insurance. Filters: `assignedToMe`, `status`, `search`, `take` |
| GET | `/api/cases/{id}` | Case detail (same insurance only) |
| POST | `/api/cases` | Create a case for the operator's insurance |
| POST | `/api/cases/{id}/assignment` | Assign (`operatorId`) or unassign (`null`) |
| GET | `/api/cases/{id}/notes` | Case notes, newest first, with author and UTC timestamp |
| POST | `/api/cases/{id}/notes` | Add a case note (`body`, max 2000 characters) |
| PUT | `/api/cases/{id}/address` | Save structured residence address, geocode it, refresh staged workshop distance/staleness |
| GET | `/api/cases/{id}/carbodyshops` | Eligible carbodyshops for the case: insurance link, active, within max driving distance, with driving duration and slot availability |
| PUT | `/api/cases/{id}/carbodyshop-selection` | Stage `{ carbodyshopId, slotKey }` on the case (no reservation until close) |
| DELETE | `/api/cases/{id}/carbodyshop-selection` | Clear staged workshop/appointment |
| GET | `/api/carbodyshops` | List carbodyshops with insurance links and slots JSON |
| GET | `/api/carbodyshops/{id}` | Carbodyshop detail |
| POST | `/api/carbodyshops` | Create carbodyshop (validates slots JSON, geocodes address) |
| PUT | `/api/carbodyshops/{id}` | Update carbodyshop (validates slots JSON, geocodes address on change) |
| DELETE | `/api/carbodyshops/{id}` | Delete carbodyshop; open staged selections are flagged stale |
| GET | `/api/carbodyshops/{id}/availability` | Current slot availability for a carbodyshop |
| GET | `/api/telephony/status` | Connector state (`connected`, `appDn`, `lastError`) |
| GET | `/api/telephony/resolve?phone=…` | Preview the routing decision for a caller |
| GET | `/api/telephony/queues` | Live PBX queues with their agents + the extension pick list |
| PUT | `/api/telephony/queues/{number}/agents` | Replace a queue's agents on the PBX (`agents: [{ number, skillGroup? }]`) |
| GET | `/api/calls` | Call ledger (`direction`, `caseId`, `take`, max 500) scoped to the insurance |
| POST | `/api/calls/outbound` | Call the customer from the operator's current extension |
| POST | `/api/calls/hangup` | Drop the operator's active call (`kind`, `id`, `mode`) |
| PUT | `/api/calls/{id}/case` | Link the operator's live inbound call to a case |
| WS | `/ws` | Operator realtime channel (auth via token or dev user) |

Examples:

```bash
curl http://localhost:8080/api/me
curl 'http://localhost:8080/api/cases?assignedToMe=true'
curl -X POST http://localhost:8080/api/cases/1/assignment \
  -H 'Content-Type: application/json' -d '{"operatorId":1}'
```

## Customer address, carbodyshops and appointments

- `PUT /api/cases/{id}/address` stores structured residence fields and keeps
  `cases.address` as formatted legacy compatibility text. The EF migration
  backfills street/city from existing free-text rows.
- Geocoding (`IGeocodingProvider`) and driving routing (`IRoutingProvider`) are
  server-side behind configurable providers (`Geocoding:*`, `Routing:*`):
  Nominatim geocoding and OSRM or OpenRouteService driving routes. They are
  mockable through interfaces in tests. Provider failures are recorded as
  metadata/warnings and never silently replaced with straight-line distance.
  `Routing:Provider=Demo` is an explicit local-demo-only deterministic offline
  routing fallback (great-circle × road factor, average urban speed); it is
  never the default and must not be used in production.
- `carbodyshops` stores contacts, structured address, lat/lng + geocoding
  metadata, active flag, notes and a validated `slots` JSON column:
  `{ "openingHours": { "monday": { "opensAt": "08:30", "closesAt": "18:00" } },
  "slots": [{ "key": "...", "startUtc": "...", "endUtc": "..." }] }`.
  `carbodyshop_insurances` is an explicit many-to-many join table.
- Selecting a workshop + slot during the call only stages it on `cases`
  (`carbodyshop_id`, appointment start/end/key, snapshot name/address/distance/
  duration, `workshop_selection_stale`). Wrap-up `DecisionTaken/Channeled`
  validates the selection (active, linked insurance, slot exists and is in the
  future, within max distance, not stale), then closes the case and books it.
- Booking is exclusive on MySQL: a transaction locks the carbodyshop row with
  `SELECT ... FOR UPDATE`, runs a locking overlap query on
  `carbodyshop_appointments`, inserts the reservation, and commits with the case
  close. Unique indexes on `case_id` and `(carbodyshop_id, slot_start_utc,
  slot_end_utc)` back it up. Losing concurrent callers receive HTTP 409
  (`code: slot_overlap`) and the case remains open.
- Closed cases are immutable in the API (address, selection, wrap-up, notes,
  callbacks, claim number, assignment, open/release all reject with 409).
- Runtime setting `workshopMaxDistanceKm` (default 20, range 1-500) is editable
  in Settings; `WORKSHOP_MAX_DISTANCE_KM` seeds the initial value.

## Data model (slice 1)

- `insurances` — `id`, `code` (AXA/GENERALI/UNIPOL), `name`, `is_active`
- `operators` — `id`, `cognito_sub` (unique), `display_name`, `email`, `insurance_id`, `is_active`
- `operator_extensions` — `operator_id`, `extension`, `valid_from_utc`, `valid_to_utc`
  (current extension = `valid_to_utc IS NULL`; every change is a new row)
- `cases` — `id`, `external_ref` (unique), `insurance_id`, citizen data
  (`first_name`, `last_name`, `tax_code`, `birth_date`, `phone`, `email`),
  structured address/geocoding fields, staged/confirmed carbodyshop + appointment
  snapshot fields, `status`, `priority`, `assigned_operator_id`
- `carbodyshops`, `carbodyshop_insurances`, `carbodyshop_appointments` — see above
- `case_notes` — `case_id`, `author_operator_id`, `body` (max 2000 characters),
  `created_at_utc`
- `call_records` — direction, status (`Dialing`/`Ringing`/`Active`/`Held`/`Ended`/`Failed`),
  phone, operator, extension, started/answered/ended, duration, 3CX call and participant ids

Business rules enforced now:

- an operator only sees cases of their own insurance;
- assignment targets must be active and belong to the same insurance;
- phone numbers are normalised to E.164 (`+393466932939`);
- an extension is 2-6 digits; the previous one is closed, not overwritten;
- case notes are append-only, written with `DateTime.UtcNow` and returned as
  ISO-8601 UTC (`…Z`); the browser renders them in the operator's local zone.


## Inspect the database with Harlequin

Harlequin needs the MySQL adapter:

```bash
pipx install harlequin
pipx inject harlequin harlequin-mysql
```

Then, from the repository root:

```bash
./scripts/harlequin.sh            # Darcula theme, writable
./scripts/harlequin.sh --read-only
HARLEQUIN_THEME=catppuccin-mocha ./scripts/harlequin.sh
```

The script connects to `127.0.0.1:3307`, database `callcenter`, user
`callcenter`. It reads `MYSQL_PASSWORD` from `.env` when present and falls back
to the compose default. It checks that the port is reachable and passes
`--profile None` so a personal Harlequin profile (for example a Postgres one)
does not break the MySQL adapter. Start the database first with
`docker compose up -d db`.

## Migrations

```bash
cd backend
dotnet ef migrations add <Name> \
  --project src/CallCenter.Core --startup-project src/CallCenter.Core \
  --output-dir Features/Shared/Infrastructure/Persistence/Migrations
```

`DesignTimeDbContextFactory` keeps migrations independent from `Program.cs`.

## Tests

```bash
cd backend
dotnet test
# or, from the root
npm run test:cs
```

## Deliberately not in this slice

- Importing calls made outside this app (XAPI `CallHistoryView`/CDR). The ledger covers
  calls started or routed by this backend.
- Queue routing/callbacks: the route point is still the destination; queues come later.
- Partner batch ingestion: cases are seeded / created via API.
- Refresh-token flow in the frontend; when the token expires, the user signs in again.
- Roles (`operator`/`supervisor`/`admin`) and a supervisor wallboard.

## Next slice candidates

1. Operator list + assignment picker (supervisor-lite) and a "new case" form.
2. SignalR notifications with a ticket endpoint.
3. XAPI call history (`CallHistoryView`/CDR) merged with the local ledger.
4. Partner batch ingestion with idempotency and run reports.
