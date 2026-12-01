# MyCarSafe Call Center

Operator workspace for an insurance call center: cases, customer/vehicle data, outbound
calls through 3CX, call ledger and operator prompts. The backend is a standalone .NET 10
service; the frontend is a React/Vite application.

## Structure

```text
backend/
  src/CallCenter.Api/
    Features/<Feature>/     # endpoint + Domain/ + Infrastructure/
    Features/Shared/        # cross-cutting persistence, realtime, seed
  tests/CallCenter.Api.Tests/
  pbx/
    SimpleRoute.cs            # 3CX Call Flow Designer script (not compiled by the API)
    README.md                 # PBX-side configuration and deployment
src/
  engine/                   # operator workspace (React + Zustand)
  i18n/                     # i18next setup and it/en catalogs
  main.tsx                  # browser entry
docker/
  web.Dockerfile            # Vite dev server used by docker compose
docker-compose.yml          # MySQL + API + web
docs/                       # architecture and requirements notes
scripts/
  3cx-history.sh            # one-shot 3CX XAPI probe
  harlequin.sh              # open the compose MySQL database
```

## Run with Docker Compose

```bash
cp .env.example .env       # then set PBX_CLIENT_SECRET if you use telephony
docker compose up --build
```

| Service | URL |
|---|---|
| Operator UI | <http://localhost:5173> |
| API | <http://localhost:8080> |
| OpenAPI | <http://localhost:8080/openapi/v1.json> |
| MySQL | `localhost:3307`, database `callcenter` |

On startup the API applies EF migrations and, with `Seed__Enabled=true`, creates three
insurances, the demo operator and eight cases. In `AUTH_MODE=Dev` there is no login: the
operator is Giulia Ferri, AXA, extension `201`.

## Local development

```bash
docker compose up -d db
npm install
npm run dev
```

`npm run dev` starts Vite on <http://localhost:5173> and the C# API on
<http://localhost:8080> with `concurrently`.

Other commands:

```bash
npm run dev:web       # Vite only
npm run dev:cs        # C# API only
npm run build         # production frontend build -> dist/
npm run preview       # preview the production build
npm run typecheck     # TypeScript
npm run test:cs       # xUnit tests
```

## Internationalization

The operator UI is translated with `i18next` + `react-i18next`. Catalogs live in
`src/i18n/locales/it.ts` and `src/i18n/locales/en.ts`; Italian is the default and the
language chosen in the top bar (or login screen) is persisted in `localStorage`. Dates,
times and plural forms follow the active language.

## Configuration

The Docker Compose stack reads `.env`. The most important variables:

| Variable | Meaning |
|---|---|
| `PBX_HOST` | 3CX host, without `https://` |
| `PBX_CLIENT_ID`, `PBX_CLIENT_SECRET`, `PBX_SCOPE` | 3CX OAuth |
| `PBX_EXTENSION` | Default/service extension |
| `PBX_INCOMING_DID` | Only calls to this DID are considered; empty = all |
| `PBX_APP_DN` | DN receiving incoming calls; defaults to the client id |
| `PBX_FALLBACK_EXTENSION` | Extension used when no operator can be resolved |
| `PBX_AUTOROUTE` | `true`: Call Control routes; `false`: the PBX queue/script owns routing |
| `TELEPHONY_ENABLED` | Start the 3CX connector |
| `PBX_REQUEST_TIMEOUT_MS`, `PBX_TOKEN_TIMEOUT_MS` | 3CX HTTP/auth timeouts |
| `PBX_CONNECT_TIMEOUT_MS`, `PBX_CLOSE_TIMEOUT_MS` | Call Control WebSocket timeouts |
| `PBX_RECONNECT_MAX_DELAY_SECONDS`, `PBX_RECONNECT_MAX_EXPONENT` | Reconnect backoff |
| `PROMPT_API_TOKEN` | Shared token for `POST /api/prompts` |
| `PROMPT_TIMEOUT_MS`, `PROMPT_MAX_TIMEOUT_MS`, `PROMPT_MAX_OPTIONS` | Prompt limits |
| `PROMPT_CASE_SELECTION_TIMEOUT_MS` | Case picker timeout for ambiguous callers |
| `PROMPT_FALLBACK_QUEUE_DN` | Queue shown in the “called while busy” notice; must match the PBX script (`805`) |
| `WRAP_UP_SECONDS` | Default after-call work window when the settings row is created (default `120`); edit it at runtime in **Configurazione**; align 3CX queue Wrap-Up Time |
| `CDR_INGESTION_*` | Post-call ingest interval, lookback, page size and page limit |
| `AUTH_MODE` | `Dev` or `Cognito` |
| `MYSQL_PASSWORD`, `MYSQL_ROOT_PASSWORD` | Compose MySQL credentials |
| `DB_SERVER_VERSION`, `DB_MIGRATION_MAX_ATTEMPTS`, `DB_MIGRATION_RETRY_SECONDS` | Database startup and migration retry settings |
| `SEED_ENABLED` | Insert the demo data on startup |
| `VITE_AUTH_MODE` | `dev` or `cognito` |
| `VITE_AUTH_API_URL` | Existing Auth API, used only in Cognito mode |
| `VITE_DEV_USER` | Dev subject, default `dev-operator` |

**Only one process may use the same `PBX_CLIENT_ID`**: 3CX invalidates the previous
token. Do not run two connectors against the same PBX.

## API overview

All endpoints require an authenticated principal, except `/api/prompts` and
`/health`.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/me` | Operator profile and current extension |
| POST | `/api/me/activate` | First login: insurance + extension |
| PUT | `/api/me/company` | Switch the operator's active company |
| PUT | `/api/me/extension` | Change today's extension |
| PUT | `/api/me/pause` | Pause/resume the operator (`{ "paused": true|false }`) |
| GET | `/api/insurances` | Active insurances |
| GET | `/api/cases` | Cases for the operator's insurance (`queue=all|claim-not-open|claim-open|callback|waiting-claim|closed`) |
| GET | `/api/cases/callbacks` | Callback banners (agreed for everyone, personal only for its operator) |
| GET | `/api/cases/lookup?q=…` | Unknown-caller lookup by plate, surname, phone, claim or reference (own company only) |
| GET | `/api/cases/{id}` | Case detail |
| POST | `/api/cases/next` | “Prossimo incarico”: lock the most urgent assignable case |
| POST | `/api/cases/{id}/open` | Lock a case to the current operator (409 if held by another) |
| POST | `/api/cases/{id}/release` | Release the operator lock (“Torna alla coda”) |
| POST | `/api/cases/{id}/wrap-up` | Per-call summary + case outcome (`Channeled`/`NotChanneled`/`NotChannelable`), callback, appointment, claim number |
| POST | `/api/cases/{id}/claim-number` | A8: opens the claim on a Channeled case (“In attesa sinistro” → “Sinistro aperto”) |
| GET | `/api/settings` | Runtime settings and company contact numbers |
| PUT | `/api/settings` | Update call window, default attempts, wrap-up time, callback reminder and company phones |
| POST | `/api/cases/{id}/assignment` | Assign or release a case |
| GET | `/api/telephony/status` | Connector state |
| GET | `/api/telephony/resolve?phone=…` | Preview the routing decision |
| GET | `/api/calls` | Call ledger |
| POST | `/api/calls/outbound` | Call the customer from the operator extension |
| POST | `/api/calls/hangup` | Drop an active inbound/outbound call |
| POST | `/api/prompts` | PBX routing decision + case selector |
| WS | `/ws` | Operator realtime channel |

The API connects to 3CX with OAuth client credentials and `/callcontrol/ws`. When
`PBX_AUTOROUTE=true`, incoming calls resolve `caller → case → operator/current
extension` and are routed with `routeto`. With `PBX_AUTOROUTE=false`, the PBX queue/
script owns routing and calls `POST /api/prompts`. Outbound calls use `makecall` from
the operator's current extension. Call records are stored in MySQL.

Realtime messages include `hello`, `me`, `telephony-status`, `incoming-call`,
`outbound-call`, `call-waiting`, `call-waiting-closed`, `call-state`, `call-ended`,
`call-dismissed`, `routing-alert` and `operator-prompt*`.

## Operator flow

The workspace follows the low-fidelity wireframe in
[`docs/figma-operator-flow.md`](docs/figma-operator-flow.md):

- **Code di lavoro**: filters by claim state, due callbacks first, search by name, claim,
  company or plate, and **Prossimo incarico** (the backend chooses and locks the case).
- **Anteprima pratica**: context rail, call action, practice summary, recent activity and
  the **Diario pratica** with internal/external notes. One operator holds a case at a time;
  the others see it read-only.
- **Chiudi chiamata**: per-call summary (decisione presa / ricontatto concordato / non
  raggiunto) and per-case outcome (canalizzato / non canalizzato / non canalizzabile).
  Callbacks, appointments, substates, notes and the claim number are recorded here.
- **In attesa sinistro**: channeled cases wait for the claim number; inserting it moves the
  case to `Sinistro aperto` and shows the simulated MyCarSafe job.
- **Chiamata in ingresso**: context strip, unknown-caller lookup by plate or surname, and
  the no-match script with the company contact number.
- **Pausa**: top-bar button available at any time, including during a call. Paused operators
  are skipped by backend routing, and the API asks 3CX to log the extension out of its queues
  so queue calls keep waiting. Resume restores availability.
- **Promemoria ricontatto**: a global reminder appears up to five minutes before a callback.
- **Configurazione** (`#/settings`): call window, default attempts, callback reminder and
  company contact numbers. Open to every operator in this PoC; admin-only in production.

SMS, email and MyCarSafe job creation are **simulated** and labelled as such in the UI.
Outbound calls are blocked outside `CallWindow` (default 9:00–20:00, Europe/Rome).

Runtime settings (call window, default max attempts, after-call wrap-up time, callback
reminder and company contact phones) live in the `app_settings` table and are edited from
`#/settings`. The API applies them immediately. PBX host, client credentials and DID remain
deployment environment variables and require a restart; they are shown read-only on that
page.

## Authentication

### Dev (default)

`AUTH_MODE=Dev` and `VITE_AUTH_MODE=dev`. The API trusts the `X-Dev-User` header,
default subject `dev-operator`; the browser sends `VITE_DEV_USER`.

### Cognito

The browser logs in through the existing Auth API; this service validates the resulting
Cognito access token.

```bash
AUTH_MODE=Cognito \
VITE_AUTH_MODE=cognito \
VITE_AUTH_API_URL=https://<auth-api-host> \
docker compose up --build
```

Vite proxies `/auth-api/*` to `<VITE_AUTH_API_URL>/api/auth/*`. Backend settings are in
`backend/src/CallCenter.Api/appsettings.json` under `Cognito`.

## 3CX operations

Useful probes, run while the C# connector is stopped (a new token invalidates the old
one):

```bash
./scripts/3cx-history.sh +393466932939
```

The API exposes:

```bash
curl http://localhost:8080/api/telephony/status
curl 'http://localhost:8080/api/telephony/resolve?phone=%2B393466932939'
```

`POST /api/prompts` is the routing endpoint called by the PBX Call Script. The backend
resolves the caller to an available operator and returns the extension immediately,
so the PBX routes the call and the phone starts ringing without waiting for a
consent click. If exactly one open case matches it is attached automatically; if
several match, the operator gets the existing popup to choose which case the call
belongs to while the call is already ringing. When the case owner is busy and the
call goes to another operator or to the fallback queue, the owner receives a
`call-waiting` notice; the call itself is not held. When 3CX later delivers that
queue call to an operator, the monitored operator extension produces a live blue
`incoming-call` banner; without monitoring, only the orange notice exists. No
case/operator or a non-2xx response still lets the script fall back to its queue.
Details are in [`backend/README.md`](backend/README.md).

## Inspect the database

Harlequin needs the MySQL adapter:

```bash
pipx install harlequin
pipx inject harlequin harlequin-mysql
./scripts/harlequin.sh
./scripts/harlequin.sh --read-only
```

## Tests

```bash
npm run test:cs
# or
cd backend && dotnet test
```

The xUnit suite covers domain validation, Call Control event parsing, participant and
status mapping, XAPI active-call matching, routing statuses, prompt management and
malformed 3CX payload handling.

## Notes

- Do not commit `.env`; rotate the 3CX client secret if it was ever shared.
- Put the API behind HTTPS in production and restrict CORS origins.
- If frontend and `/api` share a reverse-proxy host, no CORS is needed.
- The production frontend build is `dist/`; the compose web service currently runs the
  Vite dev server.
