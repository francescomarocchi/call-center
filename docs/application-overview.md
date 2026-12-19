# MyCarSafe Call Center — Application Overview

> **Status:** shared XAPI `ActiveCalls` snapshot with Call Control event refreshes.
> **Committed checkpoint:** `e97eee8` — `Add pause, queue notifications, wrap-up controls and outbound device routing`
> **Branch:** `feat/figma-alignment`
> **Last updated:** 1 December 2026

This document is the high-level introduction to the application: what it does, how the
pieces fit together, how calls flow through 3CX, what was built, and what to watch
operationally.

---

## Contents

1. [What the application is](#1-what-the-application-is)
2. [High-level architecture](#2-high-level-architecture)
3. [Frontend](#3-frontend)
4. [Backend](#4-backend)
5. [Data model](#5-data-model)
6. [3CX integration](#6-3cx-integration)
7. [Call flows](#7-call-flows)
8. [Realtime protocol](#8-realtime-protocol)
9. [Authentication and configuration](#9-authentication-and-configuration)
10. [Run and deploy](#10-run-and-deploy)
11. [What was built over these days](#11-what-was-built-over-these-days)
12. [3CX limits and operating budget](#12-3cx-limits-and-operating-budget)
13. [Demo checklist](#13-demo-checklist)
14. [Known limitations and next steps](#14-known-limitations-and-next-steps)
15. [Appendix: endpoints and environment variables](#15-appendix-endpoints-and-environment-variables)

---

## 1. What the application is

**MyCarSafe Call Center** is an operator workspace for an insurance claims call center.

Operators use it to:

- work a queue of insurance cases;
- identify incoming callers and match them to a case;
- open and lock a case while working it;
- call the customer from the browser;
- record the call outcome and the case feedback;
- schedule callbacks and receive reminders;
- see incoming calls and queue-waiting calls;
- pause and resume their availability;
- review call history and CDR-reconciled outcomes.

The backend is a standalone **.NET 10** service. The frontend is **React + Vite +
Zustand**. Data lives in **MySQL**. Telephony is **3CX**.

---

## 2. High-level architecture

```text
                         ┌────────────────────────────┐
                         │        React UI            │
                         │  cases / calls / settings  │
                         │  Zustand store + /ws       │
                         └─────────────▲──────────────┘
                                       │ REST + WebSocket
                         ┌─────────────┴──────────────┐
                         │      CallCenter.Core        │
                         │  minimal APIs + EF Core    │
                         │  realtime hub              │
                         │  telephony + CDR services  │
                         └───────┬───────────┬────────┘
                                 │           │
                  ┌──────────────▼───┐   ┌───▼────────────────────┐
                  │      MySQL       │   │        3CX PBX         │
                  │ cases, calls,    │   │ RoutePoint / CFD script│
                  │ operators, CDR   │   │ Call Control WS        │
                  └──────────────────┘   │ XAPI + CDR reports     │
                                         └────────────────────────┘
```

The API is the only component that talks to 3CX. The browser never sees 3CX
credentials.

---

## 3. Frontend

Location: `src/engine/`

### Main screens

| Area | Purpose |
|---|---|
| **Coda di lavoro** | Cases by queue, filters, search, next-case locking |
| **Case detail** | Context, claim, vehicle, recent calls, diary, call and wrap-up actions |
| **Chiamate** | Call ledger with direction, status, disposition and duration |
| **Configurazione** | Runtime settings: call window, global max attempts, wrap-up, reminders, refresh timings, company phones |
| **Agenda ricontatti** | Callback agenda and reminders |
| **Prompt case selector** | When an incoming caller has multiple matching cases |

### Key UI behaviours

- **Incoming call hero** — large blue banner with caller, case and
  “Rispondi al telefono”.
- **Outbound call banner** — compact banner with live call state.
- **Orange call-waiting notice** — shown when a caller arrives while the operator
  is busy; dismissable.
- **Wrap-up dialog** — per-call summary, outcome, callback, appointment, claim
  number.
- **Pause button** — in the top bar, available also during an active call.
- **i18n** — Italian default, English toggle, persisted in `localStorage`.
- **Dark/light theme**.
- **Realtime reconnect** — pending calls and prompts are replayed by the backend
  on `hello`.

---

## 4. Backend

Location: `backend/src/CallCenter.Core/` (with `CallCenter.Contracts`, `CallCenter.Realtime`, `CallCenter.PbxEdge` alongside).

The backend uses **vertical slices**:

```text
Features/<Feature>/
  <Endpoint>.cs
  Domain/
  Infrastructure/
```

### Main areas

| Feature | Responsibility |
|---|---|
| `Auth` | Dev/Cognito auth, operator activation, company/extension changes, pause/resume |
| `Cases` | Queue, lock, next case, detail, notes, callbacks, wrap-up, claim number |
| `Calls` | Outbound start, hangup, ledger, live trackers, CDR ingestion |
| `Prompts` | PBX `/api/prompts`, operator prompts, case selector |
| `Telephony` | 3CX OAuth, Call Control WebSocket, XAPI, routing resolver, queue status, realtime |
| `Settings` | Runtime `app_settings` and settings API |
| `Shared` | EF Core, persistence, seed, realtime connections, limits/defaults |

### Projects

| Project | Responsibility |
|---|---|
| `CallCenter.Contracts` | PBX event/command/query envelopes, shared PBX DTOs/options, realtime contracts, shared call enums/limits, UTC serialization |
| `CallCenter.Realtime` | `IRealtimePublisher` + transport-only `RealtimeHub` and local WebSocket adapter |
| `CallCenter.PbxEdge` | On-prem 3CX edge: Call Control token/socket, XAPI/ActiveCalls, queue/status/CDR transport, live call trackers and edge request dispatcher. Depends only on `CallCenter.Contracts`. |
| `CallCenter.Core` | Web host/APIs, EF Core/MySQL, routing policy, prompts, settings, CDR, registries/work state, realtime push and edge event processing |

### Important services

- `PbxEdge` ↔ `Core` messaging — the edge depends only on `CallCenter.Contracts`. Edge publishes `PbxEventEnvelope` events; core sends `PbxCommandEnvelope` / `PbxQueryEnvelope` requests through `IPbxEventPublisher`, `IPbxCommandClient` and `IPbxQueryClient`. Local hosts use `InMemoryPbxEventBus` / `InMemoryPbxRequestBus`; the same ports can be replaced by SQS/Lambda adapters.
- `ThreeCxConnector` (PbxEdge) — persistent Call Control WebSocket and reconnect, publishes participant/telephony events.
- `PbxEdgeRequestDispatcher` (PbxEdge) — handles core commands/queries (make/drop/route, tracking, queues, active calls, CDR fetch).
- `InboundCallTracker` / `OutboundCallService` (PbxEdge) — live call tracking through the shared `ActiveCallsMonitor` snapshot; publishes state/end events. No DB/shared-state/realtime access.
- `CorePbxEventProcessor` (Core) — consumes edge events, updates the call ledger, registries, work state, wrap-up and operator realtime.
- `IncomingCallRouter` (Core) — app-DN routing, queue-delivered call detection, live banner; uses edge commands/queries for 3CX operations.
- `CallHangupService` / `OutboundCallCoordinator` (Core) — ledger/realtime orchestration around edge drop/make commands.
- `CdrIngestionService` (Core) — periodic CDR reconciliation; fetches raw rows through the edge CDR query.
- `RoutingResolver` (Core) — caller → case → owner/pool → extension.
- `PbxCallStore` (Core) — EF Core persistence for live routing/tracking.
- `PromptManager` (Core) — operator prompts and case selector.
- `QueueDirectoryService` / `QueueStatusService` (PbxEdge) — 3CX queue membership and status transport, exposed through edge queries/commands.
- `OperatorWorkState` / `IncomingCallRegistry` / `CallWaitingRegistry` (Core) — store-backed live state via `ISharedStateStore` (MySQL today; Redis/DB-ready port).

---

## 5. Data model

### Main tables

| Table | Meaning |
|---|---|
| `insurances` | AXA / GENERALI / UNIPOL |
| `operators` | Operator profile, insurance, pause flag |
| `operator_extensions` | Current and historical extension per operator |
| `cases` | Customer, vehicle, claim, status, assignment, outcome, attempt counter |
| `case_notes` | Internal/external diary notes |
| `case_callbacks` | Agreed/personal callbacks, active and superseded |
| `call_records` | Local call ledger: direction, status, timings, operator, 3CX ids, disposition |
| `call_segments` | CDR segments used for reconciliation |
| `app_settings` | Runtime settings, including wrap-up time and global max attempts |
| `shared_state` | TTL-keyed shared state (`ISharedStateStore`): incoming call registry, call-waiting notices, pending prompts, operator presence, wrap-up lock, runtime settings cache |

`cases` stores only `AttemptCount`; the maximum is the global
`app_settings.default_max_attempts` and applies to all cases, including existing
ones.

### Runtime state

Cross-instance/runtime state is stored through `ISharedStateStore`
(`CallCenter.Contracts`) and the MySQL-backed `MySqlSharedStateStore`:

- `IncomingCallRegistry` — last routed incoming call per operator (`incoming:*`).
- `CallWaitingRegistry` — “called while busy” notices; replayed on reconnect (`callwaiting:*`).
- `OperatorWorkState` — after-call work lock (`workstate:*`).
- `PromptManager` pending prompts (`prompt:*`), answered/timeout removal is atomic; overdue sweep via `PromptExpiryService` or `POST /api/prompts/expire`; answer side effects run through `IPromptCompletionHandler`.
- Operator presence — per realtime connection TTL entries (`presence:*`), used by routing; written server-side by the transport adapter lifecycle (local `/ws` hub today, managed notification connect/disconnect hooks later).
- `RuntimeSettings` — wrap-up seconds mirror (`settings:wrapupSeconds`).

Live call orchestration state still kept in the on-prem edge process:
router `_incoming`, `_routed`, `_queueCalls` and active tracker dictionaries.
Swapping the shared state to Redis requires only another `ISharedStateStore`
implementation and registration.

---

## 6. 3CX integration

The stable version uses a **shared XAPI `ActiveCalls` snapshot** for live call
state and **Call Control events** for queue-delivered call detection and immediate
refreshes. All core↔edge traffic uses commands, queries and events (in-memory
transport locally, SQS/Lambda in the target deployment).

| Surface | Use |
|---|---|
| OAuth `/connect/token` | Client-credentials token, cached |
| Call Control WebSocket `/callcontrol/ws` | Participant events, request/response, queue call detection |
| Call Control `routeto` | Optional auto-route when `PBX_AUTOROUTE=true` |
| Call Control participants | Fallback state and hangup/drop |
| Call Control `GET /callcontrol/{dn}/devices` | Outbound device discovery |
| Call Control device `makecall` | Primary click-to-call path |
| XAPI `GET /xapi/v1/ActiveCalls` | Shared 1 s snapshot (`ActiveCallsMonitor`); no requests when idle |
| XAPI `Pbx.DropCall` | Hangup |
| XAPI `ReportCallLogData` | CDR history reconciliation |
| XAPI `PATCH /Users({id})` `QueueStatus` | Pause/resume queue availability |
| CFD `SimpleRoute.cs` | RoutePoint: answer, MOH, call `/api/prompts`, route, fallback 805 |

`SimpleRoute.cs` is deployed on the PBX. It is not compiled by the API.

### Required 3CX configuration

- Add operator extensions (`201`, `202`, …) to the API client’s **Additional
  extensions to monitor**.
- The API client needs Call Control access and the `xapi` scope.
- Queue `805` is the fallback queue.
- Align the 3CX queue **Wrap-Up Time** with `WRAP_UP_SECONDS`.
- `PBX_AUTOROUTE=false` when the PBX script owns routing.

---

## 7. Call flows

### 7.1 Inbound DID

```text
Caller
  → 3CX RoutePoint / SimpleRoute
  → POST /api/prompts
  → resolve caller → case → owner/pool → extension
  → create call_records row + tracker
  → WS incoming-call to operator
  → route to extension, or 805 if no operator
```

- The route point answers and plays MOH while the decision is made.
- The backend returns the extension immediately. It does not wait for a consent
  click anymore.
- If several cases match, the call is still routed and the operator receives the
  case selector.
- If the owner is busy, the call goes to another operator or `805`, and the busy
  owner receives the orange `call-waiting` notice.

### 7.2 Queue delivery (`805`)

- Queue calls bypass `/api/prompts`.
- The API client monitors the operator extensions.
- Call Control participant events produce the live blue banner with
  `reason: "QUEUE_CALL"`.
- `InboundCallTracker` follows the call through the shared XAPI `ActiveCalls`
  snapshot until it ends.
- Wrap-up opens only when XAPI says the call is gone.

### 7.3 Outbound

```text
Case detail → POST /api/calls/outbound
  → device-specific HTTP makecall
  → operator phone rings
  → operator answers
  → 3CX dials the customer
  → WS outbound-call / call-state / call-ended
  → wrap-up
```

The device-specific endpoint is essential. The legacy DN `makecall` produced
“call transfer failed” on this PBX.

### 7.4 Pause

```text
PUT /api/me/pause
  → operators.is_paused = true
  → RoutingResolver skips the operator
  → 3CX PATCH Users({id}) QueueStatus = LoggedOut
```

Resume does the inverse.

The current implementation controls the **global** 3CX queue status. If the
operator is the only agent, queue `805` becomes empty and 3CX exits the queue
instead of holding callers. That is native 3CX behaviour; a dummy agent or a
holding CFD is still needed for that case.

### 7.5 Wrap-up

- Call ends → backend sends `call-ended`.
- UI opens the wrap-up dialog.
- Operator saves summary, outcome, callback, appointment and claim number.
- Backend starts a wrap-up lock (`WRAP_UP_SECONDS`, default 120) so new
  backend-routed calls do not interrupt.
- Submitting wrap-up clears the lock.
- 3CX queue Wrap-Up Time should be aligned to the same value for queue calls.

### 7.6 CDR

- `CdrIngestionService` runs every 2 minutes.
- It reads `ReportCallLogData` with an overlapping window.
- It groups CDR segments by `MainCallHistoryId`/`CallHistoryId`.
- It matches the local `call_records` row by 3CX history id, call id, or a
  phone/time fallback.
- It writes disposition, queue/ring/talk times, termination reason and detailed
  `call_segments`.
- Calls not handled by the backend can still be reconciled and attached to a case
  when the phone matches exactly one open case.

---

## 8. Realtime protocol

Operator channel: `/ws`.

Messages include:

```text
hello
me
telephony-status
incoming-call
call-waiting / call-waiting-closed
outbound-call
call-state
call-ended
call-dismissed
call-case-linked
routing-alert
operator-prompt / operator-prompt-closed
```

On reconnect, the backend re-sends pending incoming calls, waiting notices,
prompts and the current outbound call.

---

## 9. Authentication and configuration

### Authentication

- `AUTH_MODE=Dev` — trusts the `X-Dev-User` header, default `dev-operator`.
- `AUTH_MODE=Cognito` — validates Cognito access tokens from the existing Auth
  API.

### Runtime settings

Runtime settings live in `app_settings` and are edited from **Configurazione**:

- call window;
- global max attempts (applies to all cases, including existing ones);
- callback reminder and thresholds;
- refresh intervals;
- list/search/notes limits;
- company contact phones;
- wrap-up time.

Deployment settings (PBX host, client credentials, DID, app DN) stay in
environment variables.

---

## 10. Run and deploy

### Recommended

```bash
cp .env.example .env
# set PBX_CLIENT_SECRET or the other telephony values
docker compose up -d --build
```

| Service | URL |
|---|---|
| Operator UI | <http://localhost:5173> |
| API | <http://localhost:8080> |
| OpenAPI | <http://localhost:8080/openapi/v1.json> |
| MySQL | `localhost:3307`, database `callcenter` |

On startup the API applies EF migrations and, with `SEED_ENABLED=true`, creates
the demo data.

### Local development

```bash
docker compose up -d db
npm install
npm run dev
```

Other commands:

```bash
npm run dev:web      # Vite only
npm run dev:cs       # C# API only
npm run build        # production frontend build -> dist/
npm run typecheck    # TypeScript
npm run test:cs      # xUnit tests
```

---

## 11. What was built over these days

In practical order:

1. Connected the existing operator workspace to the .NET API and 3CX.
2. Implemented the PBX Call Flow Script contract and `/api/prompts`.
3. Added case/operator/extension resolution and fallback to queue `805`.
4. Added inbound call records, live tracking and realtime call events.
5. Built the large incoming-call hero and compact outbound banner.
6. Added case matching, case selector, caller lookup and call-to-case linking.
7. Added wrap-up: per-call summary, case outcome, callbacks, appointments and
   claim number.
8. Added the callback agenda and reminders.
9. Added runtime settings and i18n.
10. Added operator pause and 3CX queue status integration.
11. Added the orange “called while you were busy” notice and queue-delivered live
    calls.
12. Fixed outbound click-to-call by moving to the device-specific `makecall`
    endpoint and selecting the right device.
13. Added a wrap-up lock so feedback time is protected.
14. Tried an event-only live-state design, hit 3CX leg/event ordering problems,
    and **reverted it** to the stable XAPI polling version.
15. Added a shared `ActiveCallsMonitor`: one XAPI request per second while any
    inbound/outbound call is tracked (none when idle), refreshed immediately by
    Call Control participant events.

---

## 12. 3CX limits and operating budget

Live state comes from a single shared `ActiveCallsMonitor`; the 3CX cost is now
constant instead of scaling with the number of calls.

| Operation | Current cadence | Risk |
|---|---|---|
| `ActiveCalls` (all inbound + outbound trackers) | **1 request/sec while a call is tracked; 0 when idle**, plus an immediate refresh on Call Control events | Constant; independent of concurrent calls |
| CDR report | Every **2 min**, up to **40 × 500** rows | Heavy reporting load |
| Device list + makecall | Per outbound call | Low |
| Queue status patch | Pause/resume only | Low |
| Call Control WebSocket | Persistent | Low, but single connection |

### Practical limits

- **Only one API process may use the same `PBX_CLIENT_ID`.** 3CX invalidates the
  older token.
- `ActiveCalls` returns the full list. `ActiveCallsMonitor` polls it once per second
  only while at least one call is tracked and stops when the last tracker ends;
  every tracker reads the same snapshot. A Call Control participant event wakes
  the monitor immediately, so ringing/answered stays sub-second.
- The initial CDR backfill (24h) is the heaviest CDR job. For the demo, increase
  `CDR_INGESTION_INTERVAL_SECONDS` or reduce
  `CDR_INGESTION_INITIAL_LOOKBACK_MINUTES`.
- Pause uses global `QueueStatus`; pausing the only queue agent empties `805` and
  3CX stops holding callers. A dummy agent or holding CFD is needed for
  “pause and keep queued”.
- The frontend cannot pick a waiting queue call; queue distribution belongs to
  3CX.
- `PBX_AUTOROUTE` must have a single owner: either the C# listener or the PBX
  script, not both.

### Safe operating profile for the demo

```text
- one API instance
- PBX_AUTOROUTE=false
- low concurrent call count
- keep the shared 1 s ActiveCalls polling (stops when idle)
- keep CDR interval at 120s or raise it
- align 3CX queue Wrap-Up Time with WRAP_UP_SECONDS
```

The **shared ActiveCalls cache** is implemented (`ActiveCallsMonitor`): one XAPI
request per second while a call is tracked, zero when idle, with an immediate
refresh on Call Control participant events. Passive TCP CDR is the next step for
the reporting load.

---

## 13. Demo checklist

1. `docker compose up -d --build`
2. Hard-refresh the browser.
3. Confirm `/api/telephony/status` shows `connected: true`.
4. Confirm the 3CX API client monitors `201` and the other operator extensions.
5. Test inbound DID → case match → blue hero → answer → wrap-up.
6. Test outbound click-to-call → phone rings → answer → customer is dialed →
   wrap-up.
7. Test pause/resume and note the queue no-agent behaviour.
8. Test a second call while busy → orange notice.
9. Call volume no longer multiplies `ActiveCalls` requests; watch the CDR interval
   and the 3CX host resources instead.

---

## 14. Known limitations and next steps

### Current limitations

- **No queue pickup from the frontend** — queue distribution is owned by 3CX.
- **Pause is global across queues** — `QueueStatus` is not per queue.
- **Pausing the last agent empties the queue** — 3CX exits the queue instead of
  holding the caller.
- **Wrap-up lock is in memory** — an API restart clears it.
- **Historical CDR is periodic** — not real time; passive TCP CDR is the future
  improvement.
- **XAPI `ActiveCalls` polling is shared** — one request per second while at
  least one call is tracked, zero when idle.
- **Hold is not exposed on the agent leg** — neither Call Control participant
  state nor XAPI `ActiveCalls` reports hold, so the tracker's `Held` status is
  effectively unused on this PBX.
- **`QueueStatus` patch may fail** — the UI shows a warning; app-side pause still
  protects backend-routed calls.

### Recommended next steps

1. **Passive TCP CDR** — remove the 2-minute report polling, keep
   `ReportCallLogData` for backfill.
2. **Queue strategy for pause** — dummy agent, holding CFD flow or queue callback.
3. **Per-queue pause** — CFD `Set Queue Extension Status` if per-queue control is
   needed.
4. **Persist wrap-up lock** — survive API restarts if required.

---

## 15. Appendix: endpoints and environment variables

### Main API endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/me` | Operator profile and current extension |
| GET | `/api/me/realtime-snapshot` | REST snapshot of initial realtime messages |
| POST | `/api/me/activate` | First login: insurance + extension |
| PUT | `/api/me/company` | Switch active company |
| PUT | `/api/me/extension` | Change today’s extension |
| PUT | `/api/me/pause` | Pause/resume the operator |
| POST | `/api/me/call-waiting/{id}/dismiss` | Dismiss busy-owner notice |
| POST | `/api/prompts/{requestId}/answer` | Answer an operator prompt |
| POST | `/api/prompts/expire` | Sweep overdue prompts (scheduler/Lambda entrypoint) |
| POST | `/api/cdr/ingest` | Run one CDR ingest pass (scheduler/Lambda entrypoint) |
| GET | `/api/insurances` | Active insurances |
| GET | `/api/cases` | Cases for the operator’s insurance |
| GET | `/api/cases/callbacks` | Callback banners |
| GET | `/api/cases/lookup` | Unknown-caller lookup |
| GET | `/api/cases/{id}` | Case detail |
| POST | `/api/cases/next` | Lock the next urgent case |
| POST | `/api/cases/{id}/open` | Lock a case |
| POST | `/api/cases/{id}/release` | Release the operator lock |
| POST | `/api/cases/{id}/wrap-up` | Per-call summary + case outcome |
| POST | `/api/cases/{id}/claim-number` | Open the claim |
| GET/POST | `/api/cases/{id}/notes` | Case diary |
| GET/PUT | `/api/settings` | Runtime settings |
| GET | `/api/telephony/status` | Connector state |
| GET | `/api/telephony/resolve` | Preview routing decision |
| GET | `/api/telephony/queues` | Live PBX queues with agents + extension pick list |
| PUT | `/api/telephony/queues/{number}/agents` | Replace queue agents on the PBX |
| GET | `/api/calls` | Call ledger |
| POST | `/api/calls/outbound` | Call the customer |
| POST | `/api/calls/hangup` | Drop an active call |
| PUT | `/api/calls/{id}/case` | Link a live call to a case |
| POST | `/api/prompts` | PBX routing decision + case selector |
| WS | `/ws` | Operator realtime channel |

### Important environment variables

| Variable | Meaning |
|---|---|
| `PBX_HOST`, `PBX_CLIENT_ID`, `PBX_CLIENT_SECRET`, `PBX_SCOPE` | 3CX OAuth |
| `PBX_EXTENSION` | Default/service extension |
| `PBX_INCOMING_DID` | Only calls to this DID are routed; empty = all |
| `PBX_APP_DN` | DN receiving incoming calls; defaults to client id |
| `PBX_FALLBACK_EXTENSION` | Extension used when no operator resolves |
| `PBX_AUTOROUTE` | `true`: Call Control routes; `false`: PBX queue/script routes |
| `TELEPHONY_ENABLED` | Start the 3CX connector |
| `PBX_REQUEST_TIMEOUT_MS`, `PBX_TOKEN_TIMEOUT_MS` | 3CX HTTP/auth timeouts |
| `PROMPT_API_TOKEN` | Shared token for `POST /api/prompts` and `POST /api/prompts/expire` |
| `PROMPT_TIMEOUT_MS`, `PROMPT_MAX_TIMEOUT_MS`, `PROMPT_MAX_OPTIONS` | Prompt limits |
| `PROMPT_CASE_SELECTION_TIMEOUT_MS` | Case picker timeout |
| `PROMPT_FALLBACK_QUEUE_DN` | Queue shown in the busy notice; match the PBX script |
| `WRAP_UP_SECONDS` | After-call work window; seed/default for `app_settings` |
| `CDR_INGESTION_*` | Post-call ingest interval, lookback, page size and page limit |
| `AUTH_MODE` | `Dev` or `Cognito` |
| `MYSQL_*` | Database credentials |
| `SEED_ENABLED` | Insert demo data on startup |
| `VITE_AUTH_MODE`, `VITE_AUTH_API_URL`, `VITE_DEV_USER` | Frontend auth |

---

*End of document.*
