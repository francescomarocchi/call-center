# Backend Technology Plan — C# / .NET and AWS

**Status:** Draft for decision  
**Version:** 0.1  
**Date:** 2026-11-14  
**Companion to:** `docs/contact-center-requirements-and-architecture.md` (v0.2)  
**Audience:** Engineering, customer stakeholders, PDX

This document turns the v0.2 requirements into a concrete backend plan: what to build in C#, what to keep, which technologies to adopt, and how to migrate from the current Node PoC without a big-bang rewrite.

---

## 1. Decision summary

| Area | Decision | Confidence |
|---|---|---|
| Backend language | **C# on .NET 10**, as a **standalone service in this repository** — no changes to `mycarsafe-ng-be` | High |
| Backend shape | One service, **vertical slices**: `Features/Auth`, `Cases`, `Calls`, `Insurances`, `Prompts`, `Telephony`, each with endpoint + Domain + Infrastructure; shared cross-cutting pieces only | High |
| Telephony connector | **Port to C# later**, as a separate host inside this repo; the Node PoC remains the reference until then | Medium-high |
| Frontend | **Keep React/TypeScript**; no rewrite. No server-state library by default | High |
| Realtime | **Raw authenticated WebSocket** at `/ws` (slice 1); SignalR optional later at scale | High |
| AuthN/AuthZ | **Cognito access token validated as a JWT**; the browser logs in through the **existing Auth API** (solution a) | High |
| Database | **MySQL 8** in Docker Compose + EF Core (Pomelo); portable to Aurora MySQL later | High |
| Scheduling | SQS delay / EventBridge Scheduler later; not in the first slice | Deferred |
| Hosting | **Docker Compose** for the first slice (MySQL + API + web); ECS later | High |
| Messaging | Outbox + SQS later; not in the first slice | Deferred |
| Migration | Strangler **within this repo**: new C# service beside the Node PoC, then retire Node | High |

**One-line answer:** yes, build the backend in C# — as a self-contained service in `call-center`, not inside `mycarsafe-ng-be`. The current slice is MySQL + one API + the React app under Docker Compose, with cases, operators, extension assignment and the 3CX connector. The temporary Node BFF has been retired.

---

## 2. Why C#, and what it will not fix

### 2.1 Benefits that actually apply

1. **The team already ships C#.** The contact center will be maintained by the same engineers who own the .NET platform; a Node service would become a specialist island.
2. **Cognito fits without extra work.** The organisation already runs a Cognito user pool and the CRM ecosystem validates its access tokens. This service validates the same issuer; no second identity stack.
3. **The existing projects are a reference, not a dependency.** `mycarsafe-ng-be` and `mycarsafe-ng-crm-fe` show the conventions (auth claims, group mapping, configuration, EF Core usage, frontend structure). We read them and copy patterns; **we do not modify them**.
4. **Independent lifecycle.** The contact center has different release cadence, data and risk from the CRM. A standalone service in this repository can ship its own Docker Compose, migrations and tests without dragging the CRM platform along.
5. **Domain fit.** Partner rules, schedules and routing are stateful, validation-heavy logic. Nullable reference types, analyzers and warnings-as-errors help.
6. **3CX ecosystem.** Call Scripts are C#, and 3CX integration samples and escalation paths are .NET-oriented.
7. **One runtime in the end.** The target is a single C# backend; the temporary Node BFF has been retired.

### 2.2 What it does not fix

- The AWS ↔ on-prem PBX network problem.
- The 3CX token single-issuer constraint (one active connector).
- The absence of queue-pickup APIs and media control.
- The need for a local interaction ledger and CDR reconciliation.
- Real-time UX quality: that is protocol and state design, not the language.

Do not justify the choice with "performance" or "websockets scale better in .NET". Node is perfectly capable of the PoC workload; the argument is organisational and domain integration.

---

## 3. Target component model

```text
                       ┌──────────────────────────────┐
        Cognito ──────▶│  CallCenter.Core (.NET)    │
                       │  - BFF / REST /v1            │
                       │  - SignalR hub (/hubs/cc)    │
                       │  - application + domain      │
                       │  - hosted workers (intake,   │
                       │    reminders, reconciliation)│
                       └───────┬──────────────┬───────┘
                               │              │
                    ┌──────────▼───┐   ┌──────▼─────────────┐
                    │ Aurora MySQL │   │ Redis: presence,   │
                    │ + outbox     │   │ tickets, backplane │
                    └──────┬───────┘   └────────────────────┘
                           │ outbox/events (SQS/EventBridge)
                    ┌──────▼───────────────────────────────┐
                    │ CallCenter.Telephony.Host (.NET)  │
                    │ single active; 3CX OAuth + WSS       │
                    └──────┬───────────────────────────────┘
                           │ Call Control WSS / XAPI
                    ┌──────▼───────┐
                    │ 3CX V20 PBX  │
                    └──────────────┘
```

Rules:

- The **API service is stateless** apart from Redis. It can run N replicas behind the ALB.
- The **telephony host is a separate process** with `desired count = 1`. It is the only process that obtains a 3CX token.
- The API never talks to 3CX directly. It publishes commands/reads state through the connector boundary (SQS command queue + Redis/SQL state, or an internal HTTP endpoint on the connector).
- Partner intake is a worker in the API at first; split it out only if batch size demands it.
- Later, realtime can be split into its own deployment without changing the contract (see §7.5).

### 3.1 Is this a BFF or a backend?

Both, in one bounded context:

- **BFF:** the operator workspace needs composition endpoints (agenda + case + thread + presence in one response) shaped for the UI.
- **Backend:** partner intake, rules, routing, scheduling and the interaction ledger are domain services.

Keep them as separate modules/folders with separate DTOs. Do **not** expose EF entities from the domain to the BFF endpoints, and do **not** put routing decisions in controllers.

---

## 4. Solution layout (this repository, vertical slices)

```text
backend/
  CallCenter.slnx
  src/CallCenter.Contracts/   PBX event/command envelopes, realtime message contracts,
                              contract versions, shared limits and UTC serialization
  src/CallCenter.Realtime/    IRealtimePublisher port + local in-process WebSocket adapter
  src/CallCenter.PbxEdge/     3CX transport edge (OAuth token, Call Control connection,
                              gateway, ActiveCalls monitor, XAPI queue services)
  src/CallCenter.Core/        web host + vertical slices
    Program.cs
    Features/
      Auth/            endpoint + Domain/ + Infrastructure/
      Cases/           endpoint + Domain/
      Calls/           endpoint + Domain/ + Infrastructure/
      Insurances/      endpoint + Domain/
      Prompts/         endpoint + Domain/ + Infrastructure/
      Telephony/       endpoint + Domain/ + Infrastructure/
      Shared/          Domain/ + Infrastructure/ (persistence, realtime hub, seed)
    appsettings.json
  tests/CallCenter.Core.Tests/
  Dockerfile
src/                   # Vite app at the repository root (operator UI in src/engine)
docker-compose.yml
```

Rules for the vertical slices:

- One folder per feature, containing endpoint, request/response DTOs, handler, validation and its own `Domain/` and `Infrastructure/`.
- Cross-feature access goes through the DbContext or a small query function, not through another feature's handler.
- `Features/Shared/` holds only truly cross-cutting technical concerns (persistence, realtime, seeding, shared validation).
- `Infrastructure/` holds only technical concerns. No domain rules there.
- No MediatR, no AutoMapper, no repository-per-entity. Minimal APIs, handlers as static/instance classes, EF Core directly.
- Each slice has at least one test; the decision-heavy ones get table tests.

The frontend stays React/TypeScript. Reuse the existing `src/engine/api.ts` style (a small typed client) and Zustand; do not add a server-state library by default.

---

## 5. Technology stack

For the first slice only a subset is needed: ASP.NET Core, EF Core + Pomelo, JwtBearer, Serilog, xUnit. Everything else is the target state and is added when its phase starts. Pin versions in this repository's own `Directory.Packages.props`.

| Concern | Technology | Notes |
|---|---|---|
| Runtime | .NET 10 / ASP.NET Core | Team skill; independent of `mycarsafe-ng-be` |
| API style | Minimal APIs, versioned `/v1` | Vertical slices; OpenAPI enabled |
| Validation | FluentValidation | Optional in the first slice |
| Persistence | EF Core + Pomelo MySQL | Migrations only; no `EnsureCreated` |
| Concurrency | concurrency tokens on case/agenda rows | Prevents lost updates |
| AuthN | `Microsoft.AspNetCore.Authentication.JwtBearer` + Cognito | Validate issuer + signing key; `cognito:groups` as roles |
| Realtime (later) | ASP.NET Core SignalR + Redis backplane | Hub auth, groups per operator/team/partner |
| Realtime client (later) | `@microsoft/signalr` | Reconnect handled by the library |
| Cache/presence (later) | Redis (`StackExchange.Redis`) | Presence TTL + heartbeat |
| Messaging (later) | SQS/SNS/EventBridge + outbox | Outbox row in the same EF transaction |
| Background work (later) | `BackgroundService` | Reminders, reconciliation |
| Resilience | `Microsoft.Extensions.Http.Resilience` (Polly) | For 3CX/XAPI calls |
| HTTP | `HttpClient` + `IHttpClientFactory` | No raw `new HttpClient()` |
| JSON | `System.Text.Json` | Wire DTOs separate from entities |
| Telephony WS (later) | `ClientWebSocket` | Same protocol as the Node implementation |
| Logging | Serilog | Correlation id, partner id, operator id |
| Tracing (later) | OpenTelemetry → CloudWatch/X-Ray | One trace per call |
| Tests | xUnit + Testcontainers MySQL + WireMock | Port Node behaviour as characterisation tests |
| Load tests (later) | k6 | Decision and notification latency |
| IaC (later) | Terraform in this repo | First slice is Docker Compose |
| Secrets (later) | Secrets Manager / SSM | PBX secret, HMAC keys, intake credentials |

Avoid adding: MediatR, AutoMapper, a second JSON library, a second ORM, TanStack Query or another server-state library, or a broker other than SQS/EventBridge.

---

## 6. Domain modules

| Module | Responsibilities | Key invariants |
|---|---|---|
| Partners | Partner CRUD, rule versions, effective dates, approval, eligibility | One active rule version per partner at a time; every case references the version used |
| Intake | Receive batch, validate, map, upsert, record run/rejects | `(partner_id, external_case_id)` unique; re-delivery is a no-op; run counts reconcile |
| Cases / Thread | Case lifecycle, thread read model, dispositions, notes | Thread order is stable; an interaction belongs to exactly one case or none |
| Scheduling | Shifts, breaks, appointments, case activities, reminders, overdue | No overlapping shifts per operator; reminder fires once (idempotent) |
| Presence | Available/Away/Break/DND/Wrap-up, current interaction, heartbeat | Expired heartbeat ⇒ not routable; transitions audited |
| Routing | Hard filters (partner eligibility, shift, presence), scoring/ordering, reason codes, fallback | Deterministic per (case, operator set, rule version, time); idempotent per call |
| Interactions | Ledger upsert from Call Control, reconciliation with CDR, attempt numbering | `(source, external_call_id)` unique; no destructive overwrite |
| Telephony | 3CX auth, socket, commands, event parsing, state machines | One token issuer; command correlation; bounded retries |
| Realtime | Ticket issuance, hub groups, notification delivery, resync snapshot | Authenticated connections only; at-least-once + client idempotency |
| Reporting | Per-partner/operator/SLA views | Partner-scoped queries only |

---

## 7. Real-time design

### 7.1 Why SignalR (target) and why raw WebSocket for slice 1

The first slice already ships an **authenticated raw WebSocket** at `/ws` (per-operator
registry, hello/status, incoming-call, call-state, call-ended, routing-alert). It has no
external dependency, matches the PoC protocol and is enough for a single API instance.
SignalR remains the target when fan-out, backplane or many app servers are needed.

SignalR is the lowest-risk choice for this team and stack: it gives connection management, groups, reconnection, backplane and typed contracts, all inside the same .NET service and auth pipeline.

| Option | Verdict |
|---|---|
| **SignalR in the API service** | **Recommended.** Same JWT pipeline, same deploy, Redis backplane, hub groups, straightforward testing |
| Raw WebSocket in .NET | Viable, but you re-implement heartbeat, reconnect, backpressure and fan-out |
| Raw WebSocket in Node | Adds a second runtime for no benefit; the PoC protocol already needs a rewrite for auth/tenancy |
| API Gateway WebSocket | Per-message cost, limited server push semantics, harder local dev, weak fit for internal fan-out |
| AppSync subscriptions | Wrong tool: not driven by GraphQL here |

### 7.2 Authenticating the WebSocket

Browsers cannot set an `Authorization` header on `new WebSocket()`. Supported patterns:

1. **Short-lived ticket (recommended).** `POST /v1/realtime/ticket` with the Cognito bearer token returns a single-use, 60-second ticket bound to the user/tenant. The client connects to `/hubs/cc?ticket=…` (or sends it as a SignalR `accessTokenFactory` value). The ticket is consumed in Redis on connect. No long-lived token in URLs/logs.
2. **Same-site `HttpOnly` cookie.** Simple if the workspace and API share a site; requires CSRF thought if the UI is ever embedded in another host.
3. **Subprotocol / `access_token` query.** Avoid; tokens leak into access logs and browser history.

Validate at connect **and** on every hub invocation: user id, groups, partner scope. Reject anonymous and expired connections. Disconnect on token expiry.

### 7.3 Message contract

- Server → client: `call.incoming`, `call.state`, `call.ended`, `presence.changed`, `agenda.changed`, `reminder.due`, `prompt.requested`, `system.status`.
- Client → server: `presence.set`, `call.answerHint`, `prompt.respond`, `resync.request`.
- Every event has `eventId`, `sequence`, `occurredAt`, `partnerId`, `operatorId` (when routed), `interactionId` (when relevant).
- Delivery is **at-least-once**. The client keeps a last-seen sequence and calls `resync.request` after reconnect; the server replies with a snapshot (agenda, presence, active call, pending prompts), not a replay of every event.
- Never send another operator's or partner's data on a shared group.

### 7.4 Presence

- Redis key per operator with TTL (for example 60 s), refreshed by client heartbeat or hub connection.
- Transitions: `available → ringing → on-call → wrap-up → available`; `away/break/dnd` override.
- The routing engine reads presence + schedule; 3CX status is derived and reconciled, never authoritative.
- On disconnect, presence decays to `unavailable` after the TTL; supervisor view shows stale connections distinctly.

### 7.5 Scaling and separation

- Start with the hub **in the API service**. It is stateless with Redis; add replicas behind the ALB.
- Enable the Redis backplane before scaling past one instance.
- Set ALB idle timeout above the heartbeat interval (for example 3600 s) and configure SignalR keep-alive.
- **Separate the realtime tier from the C# HTTP routes only when there is a measured reason** (CPU from fan-out, noisy-neighbour effects, or independent release cadence). The contract stays the same, so extraction is cheap later. There is no architectural need to run it in another language.
- Do not put business logic in the hub. The hub authenticates, subscribes to groups, and forwards notifications produced by application services.

### 7.6 React guidance

React is not the problem. Real-time bugs usually come from putting server state in a global store and hand-rolling reconnects.

- **Data fetching:** a small typed client (axios, as in the CRM frontend) or `fetch`, wrapped per feature. No global server-state library by default; add caching only where a measured need appears.
- **State:** **Zustand**, already used in both this repo and the CRM, for ephemeral UI/session state: connection status, current call phase, toasts.
- One shared connection per workspace, provided via context; no per-component sockets.
- Handle `visibilitychange`, offline/online and reconnect explicitly; resync state from the server instead of trusting accumulated client state.
- Render incoming calls from server events, not from timers.
- Data fetching and cache invalidation live in feature hooks, not in components.

---

## 8. Porting the telephony connector

The retired Node implementation was the specification for the port. Behaviour was ported, not file structure.

| Original Node module | Current C# area | Notes |
|---|---|---|
| `auth/token-provider.ts` | `Auth/ThreeCxTokenProvider` | Client credentials, refresh, one issuer, no parallel token calls |
| `callcontrol/connection.ts` | `Connection/ThreeCxConnection` | `ClientWebSocket`, reconnect with backoff, observer/event stream |
| `callcontrol/pending-requests.ts` | `Commands/PendingRequests` | `RequestID` correlation, timeout, cancellation |
| `callcontrol/wire.ts` | `Events/WireContracts` | `System.Text.Json` DTOs; keep unknown-field tolerance |
| `callcontrol/events.ts` | `Events/ThreeCxEventParser` | Pure functions, table-driven tests |
| `calls/*.ts` | `State/*` | Outgoing/incoming session state machines, hangup strategy |
| `calls/call-journal.ts` | `Interactions/InteractionLedger` | Replace JSON journal with DB + outbox events |
| `ws/commands.ts` | Application command handlers | Protocol stays JSON over the hub; do not leak raw 3CX DTOs |
| `index.ts` broadcasting | Realtime publisher | Connector emits domain events; API fans out |

Non-negotiables:

- **Single token issuer.** The host must fail fast if another instance holds the leader lock.
- **Correlation.** Every command carries a request id and a deadline; late responses are discarded.
- **Bounded queues.** Backpressure on outbound commands; never block the socket reader.
- **Graceful shutdown.** Do not drop a socket mid-call; finish or hand over, then release the lock.
- **Raw payload retention.** Store or log raw 3CX packets (redacted) for forensics; the PoC logs already proved their value.

Testing:

- Convert captured 3CX packets into golden fixtures and keep the migrated xUnit assertions.
- Replay a recorded call session through the C# state machine and assert the resulting call record.
- Do **not** run two connectors live in parallel: two token issuers break the integration. Parallelism is at fixture/replay level.

---

## 9. Data and consistency

- **Ledger first.** The `Interaction` table is the system of record for the case thread (§9.5 of the architecture doc). 3CX CDR is ingested for reconciliation and never overwrites authoritative fields silently.
- **Idempotency.** `(partner_id, external_case_id)` on cases; `(source, external_call_id)` on interactions; `(partner_id, run_key)` on ingestion runs. Enforce with unique indexes, not only code checks.
- **Outbox.** Domain events are written in the same transaction as state changes, then published to SQS/EventBridge by a relay. This keeps the ledger and the realtime notifications consistent.
- **Concurrency.** Use optimistic concurrency on case/agenda/operator rows; return `409` with a current version on conflict.
- **Tenancy.** `partner_id` on every partner-scoped entity; EF Core global query filter fed by `IPartnerScope`; reject writes without a scope.
- **Retention.** Per-partner policy; archive interactions/transcripts to S3 and delete from hot tables on schedule. Recordings stay in 3CX/S3; the database stores references.
- **Migrations.** Additive-first, expand/contract for zero-downtime; never edit an applied migration.

---

## 10. API surface (first slice)

| Method | Path | Purpose |
|---|---|---|
| GET | `/v1/me` | Identity, groups, partner/team scope |
| GET | `/v1/agenda?from&to` | Operator agenda + reminders |
| GET | `/v1/cases?status&partnerId&owner` | Case list (partner-scoped) |
| GET | `/v1/cases/{id}` | Case detail |
| GET | `/v1/cases/{id}/thread` | Ordered interactions (call thread) |
| POST | `/v1/cases/{id}/notes` | Note/activity |
| POST | `/v1/cases/{id}/disposition` | Outcome |
| POST | `/v1/calls/outbound` | Make call from operator extension |
| POST | `/v1/calls/{id}/hangup` | Hang up |
| PUT | `/v1/presence` | Set availability |
| POST | `/v1/realtime/ticket` | Single-use WebSocket ticket |
| POST | `/v1/prompts/{id}/answer` | Operator prompt response |
| POST | `/v1/admin/partners/{id}/rules` | New rule version |
| POST | `/v1/admin/intake/{partnerId}/runs` | Trigger/monitor ingestion |

Conventions: `ProblemDetails` errors, `Idempotency-Key` on POSTs that create side effects, cursor pagination, UTC timestamps, no EF entities on the wire.

---

## 11. Security plan

| Boundary | Mechanism |
|---|---|
| Browser → API | Cognito JWT (Authorization header), role/group + partner scope |
| Browser → hub | Cognito JWT at connect via ticket; group membership enforced server-side |
| 3CX Call Script → API | HMAC-SHA256 with key id + timestamp window + optional IP allowlist |
| Partner intake | Per-partner credential, allowlist, schema validation, quarantine for rejects |
| API → 3CX | OAuth client credentials, secret in Secrets Manager, single issuer |
| Machine → machine (PDX, CRM) | Cognito client-credentials or signed requests; never user tokens |
| Storage | Encryption at rest, TLS in transit, per-tenant audit |

Mandatory negative tests: partner A token on partner B case/thread/report/transcript; anonymous hub connect; expired ticket reuse; prompt request with stale/faulty credentials.

---

## 12. Observability and operations

- **One trace per call:** `prompt/route attempt → interaction upsert → notification`. Propagate `interactionId` and `correlationId`.
- Metrics: decision latency p50/p95, route success/failure by reason, WS connections, notification latency, presence age, intake accepted/rejected, reconciliation mismatches, 3CX reconnect count, token refresh failures.
- Alerts: connector down, 3CX disconnected > 1 min, decision p95 > 500 ms, intake run failed/late, Redis down, hub auth failures spike, cross-tenant 403 spike.
- Health: `/health/live` and `/health/ready`; connector readiness includes socket + token state and leader lock ownership.
- Runbooks: 3CX unreachable, token invalidated, intake replay, duplicate interactions, stuck call, Redis outage (degrade to single instance + sticky sessions), Cognito outage (existing sessions only).

---

## 13. Testing strategy

| Level | What | Tooling |
|---|---|---|
| Unit | Rule evaluation, candidate ordering, reason codes, state machines, schedule/overdue | xUnit |
| Property/table | Decision table: same inputs ⇒ same ordered targets; no ineligible operator ever selected | xUnit + generated cases |
| Integration | Repositories, tenancy filters, idempotency, outbox, migrations | Testcontainers MySQL |
| Contract | 3CX wire fixtures, prompt API, SignalR message schema | WireMock + snapshot tests |
| End-to-end | Browser connects with ticket, receives incoming event, opens thread, places call | Playwright against a stub connector |
| Load | Decision p95 under N concurrent calls; 200 WS clients fan-out | k6 |
| Migration parity | Replay recorded sessions; C# ledger equals Node journal | custom harness + golden files |

---

## 14. Migration plan from the Node PoC

**Principle: strangler, not rewrite.** The PoC stays runnable until the new path is proven. No big-bang cutover, no dual 3CX token issuers.

| Step | Work | Exit criteria |
|---|---|---|
| 0. Freeze reference (1 week) | Tag the PoC; capture 3CX wire fixtures, CDR samples, call-state sequences; write the current protocol as a contract doc; run the Node suites green | Fixtures replayable; behaviours documented |
| 1. Foundation (3–4 weeks) | `CallCenter` solution, EF Core model, migrations, partner/case/schedule modules, tenancy filters, audit, CI pipelines | CRUD + tests green; no 3CX dependency |
| 2. Intake (2 weeks) | One partner channel, validation, idempotency, run reports, rejects | Batch replay is idempotent; rejects visible |
| 3. Workspace API + realtime (3 weeks) | REST endpoints, SignalR hub, ticket auth, presence, agenda, thread read model | Two operators work concurrently; reconnect resync works |
| 4. Connector port (3–4 weeks) | C# telephony host, ported state machines, fixtures, leader lock, health | Replay parity; live outbound call works in staging |
| 5. Cut over outbound (1 week) | Point the workspace at the new API; keep PoC as fallback; soak | No regression in call success; ledger matches journal |
| 6. Inbound + routing (4 weeks) | Call Script integration, decision API, fallback, notifications | Acceptance criteria §17.1/§17.7 |
| 7. Decommission (1 week) | Remove Node service, keep tag and fixtures; update docs | Only one backend in production |

Rollback: steps 5–6 keep the PoC deployed but idle; DNS/route switch is reversible. The database is additive, so rollback never requires a destructive migration.

Effort is indicative for a team of 2–3 engineers familiar with the platform, excluding 3CX/customer discovery delays.

---

## 15. Decisions to record as ADRs

1. Backend platform: .NET 10 as a standalone service in this repository (this document).
2. Realtime transport: SignalR + Redis backplane + ticket auth.
3. Interaction ledger authoritative; 3CX CDR as reconciliation.
4. Tenancy: single database, `partner_id` isolation.
5. Database engine: Aurora MySQL vs PostgreSQL.
6. Connector hosting: ECS `desired count 1` + leader lock; no Lambda.
7. Intake channel and file format for phase 1.
8. PDX division of responsibility.
9. Reminder engine: SQS delay/EventBridge vs Quartz.
10. Call Script authentication (HMAC key management and rotation).

---

## 16. Risks specific to this plan

| Risk | Impact | Mitigation |
|---|---|---|
| Porting the connector loses edge-case behaviour | Live call failures | Fixture replay, parity harness, staged cutover, keep PoC fallback |
| Coordinating with the existing CRM schema | Duplicate customer/case models | Decide ownership early; reference by id; sync via events, no dual writes |
| Two token issuers during migration | 3CX invalidates tokens | Only the active host authenticates; never run both live |
| SignalR behind ALB misconfiguration | Dropped connections | Sticky sessions or Redis backplane; idle timeout; load test |
| Cognito integration late | Rework of auth seams | Build the seam in step 1; validate tokens behind a feature flag |
| Rule engine becomes code | Per-partner deployments | Rules are data; decision-table tests; versioning + approval |
| Over-engineering microservices | Delivery slows | One API deployable + one connector; split only on evidence |
| MySQL vs Postgres debate delays start | Schedule slip | Decide in step 0; default to the platform's MySQL |

---

## 17. Definition of done (backend, first slice)

- Two operators use the workspace concurrently with independent presence and agendas.
- A partner batch is ingested idempotently, with a run report and rejects.
- Cases and threads are partner-isolated, with negative-access tests.
- Outbound calls originate from the authenticated operator's extension and land in the case thread.
- Inbound calls reach an eligible operator (or fallback) with case context within the latency target.
- WebSocket connections require a valid Cognito identity; anonymous and cross-tenant connections are rejected.
- Reconnect restores agenda, presence and pending notifications without duplicate state.
- Traces, metrics, dashboards and alerts cover the call path end to end.
- The Node PoC is either decommissioned or clearly documented as non-production.

---

## 18. Implementation status — slice 1 (2026-11-14)

Delivered in this repository:

- `backend/` — .NET 10 minimal API, vertical slices, EF Core 9 + Pomelo MySQL.
- `docker-compose.yml` — MySQL 8.4, API, Vite web; one command to install.
- Tables: `insurances`, `operators`, `operator_extensions`, `cases`; EF migration committed.
- Auth: Cognito JWT validation plus `Auth:Mode=Dev` for offline demos; solution (a) wired in
  the frontend through a Vite `/auth-api` proxy.
- Operator flow: activate (insurance + extension), change extension daily (history kept),
  list cases scoped to the operator's insurance, filter “only mine”, assign/unassign.
- Telephony: C# OAuth + Call Control listener + reconnect, incoming participant lookup,
  case/operator/extension resolution, `routeto`.
- Outbound: `makecall` from the operator's current extension, per-call socket, shared
  `ActiveCallsMonitor` snapshot (call socket as stale fallback), `call_records` ledger
  (dialing/ringing/active/held/ended, duration).
- PBX prompt API: `POST /api/prompts` with targeted consent — resolve
  `meta.caller → case → operator`, prompt only that operator (Accept/Decline),
  open the case in the UI, return the extension to the script on accept, non-2xx
  on decline so the script falls back.
- Routing ownership: `PBX_AUTOROUTE=true` lets the C# listener route; `false` leaves
  routing to the PBX queue/script, which calls `POST /api/prompts`.
- Realtime: authenticated `/ws`, per-operator delivery, incoming/call-state/call-ended,
  telephony status, reconnect with pending-call replay.
- Operator busy state: consent acceptance marks the operator in-call, disables
  assign/release/call/extension actions, and is released by `dismiss-call`
  (inbound, manual) or `call-ended` (outbound).
- Hangup/reject: `POST /api/calls/hangup` drops the participant on the
  operator's extension (`drop`), for both inbound consent calls and outbound
  calls; 3CX refusal is surfaced as an error.
- Inbound ledger: consent accept creates an inbound `call_records` row;
  `InboundCallTracker` reads the shared `ActiveCallsMonitor` snapshot (falling back
  to the extension participants when stale) and updates Ringing/Active/Held/Ended,
  answer time and duration, then clears the busy state. Calls that never appear
  within 20s become `Failed`.
- Seed data (3 insurances, 8 citizens with phone numbers) and 163 unit tests.

Not yet: passive TCP CDR, per-queue pause, persisted wrap-up lock, partner batch
ingestion, SignalR backplane, supervisor roles, refresh-token flow.

Path convention in the slice is `/api/...`; the target versioned prefix `/v1` can be added
when the public contract stabilises.
