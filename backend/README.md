# Call Center API (C#)

First vertical slice of the contact-center engine: cases, citizens, phone numbers, insurances,
operators and the operator's daily extension.

This is a **standalone service in this repository**. It does not modify or depend on
`mycarsafe-ng-be`. It reuses the organisation's conventions (Cognito JWT validation as in
the CRM API, MySQL, minimal APIs) but its lifecycle is independent.

## Stack

- .NET 10, ASP.NET Core minimal APIs, vertical slices (`Features/<UseCase>`)
- EF Core 9 + Pomelo MySQL
- JWT bearer validation for Cognito (solution a: the frontend logs in through the existing
  Auth API, this API only validates the token)
- xUnit tests for the domain validation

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

The API connects to 3CX itself, using the same wire protocol proven by the Node PoC:

- OAuth client-credentials token (`/connect/token`), cached and refreshed per connect;
- one persistent `wss://{host}/callcontrol/ws` listener (single active instance, single token issuer);
- participant upsert/remove events, request/response correlation by `RequestID`;
- incoming calls on the service-principal DN (`a21` by default): read the participant,
  match the caller DID, resolve case → operator → current extension, then `routeto`;
- outbound calls from the case detail: `makecall` from the operator's current extension,
  a dedicated socket for the call, polling `/callcontrol` for ringing/active/ended;
- every routing decision is stored in `routing_decisions`; every real call is stored in
  `call_records` (direction, status, answered/ended, duration, operator, extension);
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
previous token. Stop the Node BFF (`npm run dev:api`) before starting this API.

Inspect the telephony state and the routing decision for a number without placing a call:

```bash
curl http://localhost:8080/api/telephony/status
curl 'http://localhost:8080/api/telephony/resolve?phone=%2B393466932939'
```

The second endpoint returns `CASE_OWNER`, `INSURANCE_POOL`, `NO_OPERATOR`, `NO_CASE`
or `NO_CALLER_ID`, with the operator and extension that would be used.



## PBX prompt API (`POST /api/prompts`)

This is the endpoint the existing PBX Call Script calls. It works exactly like the
old Node BFF: the HTTP request stays open until an operator answers on `/ws` (first
valid answer wins), or until the timeout/disconnect.

```bash
curl -X POST http://localhost:8080/api/prompts \
  -H 'Content-Type: application/json' \
  -H 'X-Api-Token: <PROMPT_API_TOKEN>' \
  -d '{
    "title": "Chiamata in ingresso",
    "question": "Da +393466932939. A quale interno inoltro?",
    "options": ["201", "202"],
    "timeoutMs": 30000,
    "meta": { "callId": 42, "caller": "+393466932939" }
  }'
```

`options` accepts strings or `{ "value": "201", "label": "201 · Giulia" }`.
If omitted, the current extensions of active operators are used. `allowCustom`
lets the operator type a free value. `timeoutMs` defaults to 30 s, max 120 s.

Responses:

- `200 { ok: true, requestId, answer, status: "answered", at, latencyMs }`
- `408 { ok: false, requestId, status: "timeout", error }`
- `503 { ok: false, ... }` when no operator workstation is connected or the
  request was cancelled (PBX disconnected)
- `401` when `PROMPT_API_TOKEN` is set and `X-Api-Token` / `Bearer` is wrong
- `400` for invalid options

WebSocket protocol (same as the old dialer):

- server → browser: `operator-prompt`, then `operator-prompt-closed`
- browser → server: `{ "type": "operator-prompt-answer", "requestId": "...", "value": "201" }`
- server → answering browser: `operator-prompt-result`

The operator UI now renders this popup (`PromptCard`), including `meta.caller`
when present. Unanswered prompts are re-sent to a reconnecting workstation.

If the PBX script owns routing, set `PBX_AUTOROUTE=false` so the C# Call
Control listener does not route the same call in parallel.

## 3CX Call Script routing API (alternative)

This is the contract the PBX script uses when 3CX owns the call and asks the
backend where to route it. It is exposed both as `/api/callflow` and `/v1/callflow`.

Authentication: set `CALLFLOW_API_KEY` and send `X-Callflow-Key: <key>`.
If the key is empty the endpoints are open (local experiments only).
HMAC signing is not implemented yet.

**Register + decide**

```bash
curl -X POST http://localhost:8080/api/callflow/calls \
  -H 'Content-Type: application/json' \
  -H 'X-Callflow-Key: change-me' \
  -d '{
    "callflowCallId": "cf_01J...",
    "startedAt": "2026-11-14T09:14:00Z",
    "direction": "inbound",
    "caller": { "number": "+393466932939", "name": "Mario Rossi" },
    "did": "390244401621"
  }'
# -> { "interactionId": "...", "pollAfterMs": 0 }

curl http://localhost:8080/api/callflow/calls/<interactionId>/decision \
  -H 'X-Callflow-Key: change-me'
# -> {
#      "decisionId": "dec_...",
#      "interactionId": "...",
#      "action": "route",
#      "targets": [{ "type": "extension", "value": "201", "timeoutSec": 15 }],
#      "fallback": null,
#      "reasonCode": "CASE_OWNER",
#      "ttlSec": 60
#    }
```

`reasonCode` is one of `CASE_OWNER`, `INSURANCE_POOL`, `NO_CASE`, `NO_OPERATOR`,
`NO_CALLER_ID`. If no operator exists and `PBX_FALLBACK_EXTENSION` is set, the
fallback is returned as the target; otherwise `action` is `reject`.

**Report events / end**

```bash
curl -X POST http://localhost:8080/api/callflow/calls/<interactionId>/events \
  -H 'Content-Type: application/json' -H 'X-Callflow-Key: change-me' \
  -d '{"event":"route_succeeded","at":"2026-11-14T09:14:02Z"}'

curl -X POST http://localhost:8080/api/callflow/calls/<interactionId>/events \
  -H 'Content-Type: application/json' -H 'X-Callflow-Key: change-me' \
  -d '{"event":"answered","at":"2026-11-14T09:14:10Z"}'

curl -X POST http://localhost:8080/api/callflow/calls/<interactionId>/end \
  -H 'Content-Type: application/json' -H 'X-Callflow-Key: change-me' \
  -d '{"reason":"caller_hangup","endedAt":"2026-11-14T09:16:31Z"}'
```

Accepted events: `route_attempt`, `route_succeeded`, `route_failed`,
`fallback_used`, `answered`, `connected`, `caller_hangup`, `call_ended`, `error`.
Registration is idempotent by `callflowCallId`; a retried POST returns the same
`interactionId` without creating a second call record.

**Choose one routing owner**

- `PBX_AUTOROUTE=true` (default): the C# Call Control listener routes incoming
  calls itself (`routeto`). Do not also point the Call Script at `/api/callflow`
  for the same calls, or the call is routed twice.
- `PBX_AUTOROUTE=false`: the listener only observes; the Call Script is the
  routing owner. The callflow API resolves the target, creates the call record
  and notifies the operator over `/ws`; the script calls `RouteToAsync`.

## Endpoints

All endpoints require an authenticated principal.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/me` | Operator profile, current extension, insurance. `404` if not activated |
| POST | `/api/me/activate` | First login: link subject to insurance + set extension |
| PUT | `/api/me/extension` | Change today's extension (history is kept) |
| GET | `/api/insurances` | Active insurances for the activation form |
| GET | `/api/cases` | Cases of the operator's insurance. Filters: `assignedToMe`, `status`, `search`, `take` |
| GET | `/api/cases/{id}` | Case detail (same insurance only) |
| POST | `/api/cases` | Create a case for the operator's insurance |
| POST | `/api/cases/{id}/assignment` | Assign (`operatorId`) or unassign (`null`) |
| GET | `/api/telephony/status` | Connector state (`connected`, `appDn`, `lastError`) |
| GET | `/api/telephony/resolve?phone=…` | Preview the routing decision for a caller |
| GET | `/api/calls` | Call ledger (`direction`, `caseId`, `take`) scoped to the insurance |
| POST | `/api/calls/outbound` | Call the customer from the operator's current extension |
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
- `routing_decisions` — caller phone, DID, case/operator, extension, reason
  (`CASE_OWNER`/`INSURANCE_POOL`/`NO_CASE`/`NO_OPERATOR`), outcome, call and
  participant ids, error, timestamp
- `call_records` — direction, status (`Dialing`/`Ringing`/`Active`/`Held`/`Ended`/`Failed`),
  phone, operator, extension, started/answered/ended, duration, 3CX call and participant ids

Business rules enforced now:

- an operator only sees cases of their own insurance;
- assignment targets must be active and belong to the same insurance;
- phone numbers are normalised to E.164 (`+393466932939`);
- an extension is 2-6 digits; the previous one is closed, not overwritten.

## Migrations

```bash
cd backend
dotnet ef migrations add <Name> \
  --project src/CallCenter.Api --startup-project src/CallCenter.Api \
  --output-dir Infrastructure/Persistence/Migrations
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

- Hanging up from the web app: the operator hangs up on the 3CX client/phone.
- Importing calls made outside this app (XAPI `CallHistoryView`/CDR). The ledger covers
  calls started or routed by this backend.
- Queue routing/callbacks: the route point is still the destination; queues come later.
- Partner batch ingestion: cases are seeded / created via API.
- Refresh-token flow in the frontend; when the token expires, the user signs in again.
- Roles (`operator`/`supervisor`/`admin`) and a supervisor wallboard.

## Next slice candidates

1. Operator list + assignment picker (supervisor-lite) and a "new case" form.
2. SignalR notifications with a ticket endpoint, then incoming-call events.
3. Port the 3CX Call Control connector and place calls from the case row.
4. Partner batch ingestion with idempotency and run reports.
