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
src/CallCenter.Api/
  Features/
    Auth/           Domain/ + Infrastructure/
    Cases/          Domain/
    Calls/          Domain/ + Infrastructure/
    Insurances/     Domain/
    Prompts/        Domain/ + Infrastructure/
    Telephony/      Domain/ + Infrastructure/
    Shared/         Domain/ + Infrastructure/ (persistence, realtime, seed)
  Program.cs
  appsettings.json
```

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
The seed creates three insurances, the dev operator and eight cases.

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
dotnet run --project src/CallCenter.Api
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
  a dedicated socket for the call, polling `/callcontrol` for ringing/active/ended;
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

**Only one process may connect to 3CX with the same client id**: 3CX invalidates the
previous token.

Inspect the telephony state and the routing decision for a number without placing a call:

```bash
curl http://localhost:8080/api/telephony/status
curl 'http://localhost:8080/api/telephony/resolve?phone=%2B393466932939'
```

The second endpoint returns `CASE_OWNER`, `INSURANCE_POOL`, `NO_OPERATOR`, `NO_CASE`
or `NO_CALLER_ID`, with the operator and extension that would be used. When several
assigned open cases match the same phone number, the resolver evaluates all of them
and picks one whose owner or insurance pool has an online operator with no active
call. Unassigned cases are skipped and go to the fallback path.



## PBX prompt API (`POST /api/prompts`)

The endpoint the PBX queue/script calls. The backend chooses the operator; the
operator then chooses how to receive the call.

The PBX-side Call Flow Designer script that calls this endpoint is checked in at
[`pbx/SimpleRoute.cs`](pbx/SimpleRoute.cs); see [`pbx/README.md`](pbx/README.md)
for its configuration and deployment.

Flow:

1. The script sends `meta.caller` and the registered extensions it would accept.
2. The backend resolves `caller → assigned open matching cases → available operator`.
   Unassigned cases are skipped. For each assigned case it checks the owner, then
   the insurance pool. An operator is available only when active, with a current
   extension, an open browser session and no active call. Owners win; otherwise
   the least recently called operator is chosen.
3. The prompt is sent **only to that operator's workstation** as a blocking modal.
   It lists every open case of the caller for the operator's insurance, including
   unassigned cases.
4. The operator can:
   - receive the call with one of the cases (the case is attached to the call and
     an unassigned case is taken by the operator);
   - receive the call without a case;
   - decline.
5. Receive → `200 { ok: true, answer: "<ext>", caseId }` → the script routes the call.
   Decline/timeout/no case/operator offline → non-2xx → the script falls back to
   its queue.
6. The `options` sent by the script are only a guard: the target extension must
   be among them, because the script validates the answer locally. They are no
   longer shown to the operator.

```bash
curl -X POST http://localhost:8080/api/prompts \
  -H 'Content-Type: application/json' \
  -H 'X-Api-Token: <PROMPT_API_TOKEN>' \
  -d '{
    "title": "Chiamata in ingresso",
    "question": "Da +393466932939. A quale interno inoltro?",
    "options": ["201", "202"],
    "timeoutMs": 30000,
    "meta": { "callId": "abc", "caller": "+393466932939", "dn": "a21" }
  }'
```

Responses:

- `200 { ok: true, requestId, answer, caseId, status: "answered", at, latencyMs }`
- `409` operator declined, `NO_CASE`, `NO_OPERATOR`, or extension not offered
- `408` timeout
- `503` target operator offline or request cancelled (PBX disconnected)
- `401` when `PROMPT_API_TOKEN` is set and `X-Api-Token` / `Bearer` is wrong

WebSocket protocol:

- server → target browser: `operator-prompt`, then `operator-prompt-closed`
- browser → server:
  `{ "type": "operator-prompt-answer", "requestId": "...", "value": "201", "caseId": 42 }`
  (`caseId` is optional; omit it to receive without a case, or use
  `"value": "__decline__"` for Rifiuta)
- server → answering browser: `operator-prompt-result`

`meta.caller`, `extension` and the full `cases` array are added by the backend.
Unanswered prompts are re-sent only to the target operator on reconnect.

No PBX script change is required for consent: the returned answer is one of the
extensions the script offered, and a non-2xx response already triggers its 805
fallback.

On receive the backend also sends an `incoming-call` message with
`reason: "CONSENT"` to the operator. The UI uses it as the "busy" state and
disables assign/release, call and extension change. If the operator selected a
case, the UI opens that case; otherwise no case detail is opened. When the
operator clicks **Ho finito**, the browser sends `dismiss-call`; the backend
removes the pending notification and broadcasts `call-dismissed` to all tabs.

On consent accept the backend also creates an inbound `call_records` row and
starts `InboundCallTracker`. Both inbound and outbound tracking use **XAPI
`/xapi/v1/ActiveCalls`** (Call Control participant queries only see the
application DN on this PBX): `Dialing → Ringing → Active/Held → Ended`, with the
3CX call id and conversation duration. The busy state clears automatically when
the call disappears. If no active call involving the operator appears within
20 seconds, the record is marked `Failed`.

The UI localises the states: `Dialing → Composizione`, `Ringing → Squillo`,
`Active → In corso`, `Held → In attesa`, `Ended → Terminata`.

Outbound calls clear the busy state automatically on `call-ended`. Inbound
consent calls expose:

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
  routing and calls `POST /api/prompts` for the operator consent.

The queue configuration, prompts and fallback remain in 3CX.

## Endpoints

All endpoints require an authenticated principal.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/me` | Operator profile, current extension, insurance. `404` if not activated |
| POST | `/api/me/activate` | First login: link subject to insurance + set extension |
| PUT | `/api/me/company` | Switch the active insurance company |
| PUT | `/api/me/extension` | Change today's extension (history is kept) |
| GET | `/api/insurances` | Active insurances for the activation form |
| GET | `/api/cases` | Cases of the operator's insurance. Filters: `assignedToMe`, `status`, `search`, `take` |
| GET | `/api/cases/{id}` | Case detail (same insurance only) |
| POST | `/api/cases` | Create a case for the operator's insurance |
| POST | `/api/cases/{id}/assignment` | Assign (`operatorId`) or unassign (`null`) |
| GET | `/api/cases/{id}/notes` | Case notes, newest first, with author and UTC timestamp |
| POST | `/api/cases/{id}/notes` | Add a case note (`body`, max 2000 characters) |
| GET | `/api/telephony/status` | Connector state (`connected`, `appDn`, `lastError`) |
| GET | `/api/telephony/resolve?phone=…` | Preview the routing decision for a caller |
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

## Data model (slice 1)

- `insurances` — `id`, `code` (AXA/GENERALI/UNIPOL), `name`, `is_active`
- `operators` — `id`, `cognito_sub` (unique), `display_name`, `email`, `insurance_id`, `is_active`
- `operator_extensions` — `operator_id`, `extension`, `valid_from_utc`, `valid_to_utc`
  (current extension = `valid_to_utc IS NULL`; every change is a new row)
- `cases` — `id`, `external_ref` (unique), `insurance_id`, citizen data
  (`first_name`, `last_name`, `tax_code`, `birth_date`, `phone`, `email`),
  `status`, `priority`, `assigned_operator_id`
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
  --project src/CallCenter.Api --startup-project src/CallCenter.Api \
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
