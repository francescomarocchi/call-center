# Contact Center Requirements and Architecture

**Status:** Draft for discussion  
**Version:** 0.2  
**Date:** 2026-11-14  
**Audience:** Customer stakeholders, 3CX account team/partner, PDX, engineering  
**Scope:** Multi-operator contact center acting as a case gateway for partner insurance companies: daily case intake and per-partner rules, operator scheduling and presence, inbound/outbound voice, per-case call thread, local interaction history, real-time operator workspace, Cognito-based auth, AWS-hosted backend with on-premise 3CX. Transcription and WhatsApp/Facebook remain later phases.

---

## 1. Executive summary

The customer is building a real, **multi-operator contact center** on top of an on-premise 3CX V20 PBX. The project started from a working PoC that used the 3CX Call Control API for outbound calls and simple inbound notifications; the backend has since been ported to a C#/.NET service, while the target operating model remains a production service.

The commercial model is a **case gateway for partner insurance companies**:

- Each partner sends the customer a **daily batch of cases** it wants handled by the customer’s car body centers (carbodyshops).
- Each partner has its **own rules**: priorities, SLAs, opening hours, allowed campaigns, which carbodyshops and operators may handle its cases, announcements and branding.
- The contact center **places most of the calls and receives some**: operators work the agenda outbound, and inbound calls must reach the right operator for the right case.
- **PDX** co-runs the outbound campaign activity with the customer; the exact division of responsibility (who owns the dialing list, the outcome write-back, and the campaign reporting) is still to be defined.

The target operating model is:

- The **backend owns the business logic**: partner rules, case intake, operator schedules and presence, case ownership, routing decisions, interaction history and audit.
- **3CX owns the media and telephony**: call legs, prompts, Music on Hold, queues, callbacks, recordings, and the final routing execution.
- The **frontend is a real-time operator workspace and scheduler**: agenda, incoming-call notification, case timeline, outbound call guidance, reminders. It is React because that is the team’s skill set; real-time behaviour is a backend/protocol concern, not a React limitation.
- **3CX Call Scripts** are the bridge for routing decisions that cannot be expressed natively in 3CX. The Call Script asks the backend where to route the call; the backend answers; the script routes the call.
- **Authentication is centralised in Amazon Cognito** and is out of scope for the PoC, but the backend, the REST API and the WebSocket tier must all be designed to consume Cognito JWTs.

Two terminology decisions follow from this:

- **BFF vs backend.** The operator-facing, response-shaping layer is a BFF; the routing engine, intake and case domain are backend services. They can live in the same deployable at first, but they are different responsibilities and the document names them separately.
- **Local interaction store vs PBX history.** The backend keeps an authoritative local record of every interaction and of the **call thread per case**; 3CX CDR/reporting remains a reconciliation source and the owner of media, not the system of record (see §9.5).

The previous blocker — picking a queued call from the application and choosing an extension manually — is no longer a central requirement. Native 3CX queues can handle distribution, prompts, MOH, callbacks, and agent selection. The backend decides **which queue or extension** a call should go to, based on partner rules, case data and the operator schedule.

The main architectural risk is no longer the Call Control API itself. It is the integration surface around it:

- how the backend and 3CX communicate in both directions,
- how partner case batches are ingested, validated and mapped to rules,
- how operator schedules, presence and current workload drive routing,
- how the local interaction/call-thread store stays consistent with 3CX CDR,
- how the AWS-hosted backend reaches an on-premise PBX, and how the PBX reaches the backend,
- how the REST and WebSocket tiers are authenticated with Cognito and isolated per partner,
- which parts of the design 3CX supports as a reference architecture.

This document defines the requirements, the proposed architecture, the integration contracts, the open questions, and a phased roadmap. The companion document `docs/backend-technology-plan.md` turns the decisions into a concrete C#/.NET and AWS technology plan and a migration path from the PoC.

---

## 2. Goals, non-goals, and success criteria

### 2.1 Goals

1. Callers always hear a prompt and/or Music on Hold while waiting; never silence.
2. The platform acts as a **case gateway for multiple partner insurance companies**:
   - a daily, idempotent case intake per partner,
   - per-partner rules (priority, SLA, hours, carbodyshop eligibility, operator eligibility, announcements),
   - strict data isolation between partners.
3. Routing is driven by backend business logic:
   - operator schedules, shifts and breaks,
   - partner rules and case ownership,
   - customer/carbodyshop relationships,
   - priority and SLA,
   - operator availability and current workload,
   - language/skill requirements.
4. Multiple operators work concurrently, each with their own extension, presence and agenda.
5. The operator has a **real-time, case-centric workspace**:
   - current customer and case context,
   - incoming-call notification with case context,
   - the **call thread per case** (all calls that share the same incident case),
   - recordings and transcripts (later phases),
   - agenda, reminders and next actions.
6. Inbound calls can be routed to:
   - a specific extension,
   - a queue,
   - a fallback queue/voicemail,
   - a callback flow,
   - or rejected with an appropriate announcement.
7. Outbound calls can be initiated from the case/agenda, using the operator’s extension, and are attached to the case thread.
8. The backend keeps a local, authoritative interaction history, reconciled with 3CX CDR, so history is queryable and complete even when 3CX reporting is limited.
9. Authentication and authorization are centralised in Amazon Cognito; every REST and WebSocket surface is designed to enforce it.
10. The system degrades gracefully if the backend, AWS, or the network is unavailable.
11. The solution is operable, secure, auditable, and supportable by 3CX and the customer.

### 2.2 Non-goals (for the first phase)

- Building a softphone or media stack inside the backend.
- Controlling queue legs or picking queue calls from the frontend.
- Implementing Cognito itself, user administration, or the partner-facing portal (design must allow them; implementation is later).
- Predictive dialing with answering-machine detection.
- Full workforce management (WFM) optimization and forecasting.
- Replacing 3CX recording, queue reporting, or native chat unless required.
- Multi-region active/active and formal HA. Phase 1 is single-region with a single active telephony connector.
- Writing outcomes back into the CRM/PDX systems as the system of record; phase 1 may export or emit events.

### 2.3 Success criteria

- A partner’s daily batch is ingested completely and idempotently; re-delivery does not duplicate cases.
- Two partners’ cases, rules and calls never leak into each other’s views, reports or routing decisions.
- Caller hears audio within a defined target (for example, less than 2 seconds after the call is answered by the PBX).
- Routing decision is returned within a defined target (for example, p95 < 500 ms) or a fallback is applied.
- No call is left in silence or stuck because the backend is slow or unavailable.
- With N operators online, an inbound call for a known case reaches the eligible operator (or the documented fallback) and the workspace shows the case context before/while the phone rings.
- The operator sees the complete call thread for a case, including calls handled outside the workspace.
- Inbound notification reaches the browser within a defined latency (for example, p95 < 1 s) and survives a reconnect without losing state.
- The solution passes security, privacy, and operational readiness reviews, including tenant isolation and authenticated WebSockets.
- Transcripts and WhatsApp/Facebook are out of the first-phase acceptance criteria but must not be architecturally blocked.

---

## 3. Current state and constraints

### 3.1 Current solution (PoC)

The current application is a working slice of the target architecture, not the final contact center:

- runs a C#/.NET 10 API with EF Core/MySQL, a `/ws` realtime channel and the operator workspace,
- obtains an OAuth token from 3CX,
- opens Call Control WebSockets to the PBX,
- places outbound calls with `/callcontrol/{extension}/makecall`,
- listens for incoming calls on the service-principal DN (`PBX_APP_DN`, normally `a21`),
- sends `incoming-call` events to the frontend and resolves the target operator,
- routes an incoming call with `/callcontrol/a21/participants/{id}/routeto`,
- records routed and outbound calls in the `call_records` ledger,
- shows cases from the database, the operator's call ledger and PBX consent prompts.

Explicit simplifications still to remove:

- cases are seeded or created via API; there is no partner batch intake or scheduler yet;
- operator presence is limited to an authenticated WebSocket connection;
- no partner model, per-partner rules or daily case intake;
- imported XAPI/CDR call history is not implemented; the ledger covers calls started or routed by this backend;
- Cognito roles and a supervisor wallboard are not implemented;
- queue routing/callbacks and media prompts belong to the 3CX configuration.

#### 3.1.1 What the current slice already proves

- OAuth client-credentials and single-token discipline against 3CX.
- Call Control WSS, request/response correlation, event parsing, outgoing call state machine.
- Incoming-call notification and `routeto` on a route point.
- Operator consent prompts with accept/decline and a fallback path.
- Per-operator extensions, insurance scoping, routing decisions and a persistent call ledger.
- A real-time React workspace with Zustand state and an authenticated WebSocket.
- xUnit tests over validation, Call Control parsing, status mapping, XAPI matching and prompts.

### 3.2 The silence problem

The inbound DID is routed to the 3CX API application/route point (`a21`). 3CX answers the call almost immediately, so the caller is `Connected` on the route point. That route point has no audio, so the caller hears silence until the operator chooses an extension and `routeto` replaces the route point with the destination.

The Call Control API does not expose a `hold` or `play prompt` action. The available participant actions are `drop`, `answer`, `divert`, `routeto`, `transferto`, `attach_participant_data`, and `attach_party_data`. Audio injection is possible only through the media stream endpoint for applications directly handling the call, which is explicitly out of scope for this project.

**Conclusion:** the caller audio must be produced by 3CX, either by a queue or by a Call Script/route point that plays prompts and MOH.

### 3.3 3CX Call Control API constraints

The following constraints are important for the design:

| Area | Constraint |
|---|---|
| Queue pickup | There is no documented API to pick a queued call on a chosen extension. Queue calls are owned by the queue engine. |
| Queue participant control | `answer` / `divert` / `routeto` on queue participants is not reliably supported; attempts commonly return `403`. |
| Media control | No `hold` or `play prompt` action. Audio streaming is only for applications directly connected to the call and is out of scope. |
| Direct device control | `answer` works only for RoutePoint participants or devices that expose `direct_control` (UACSTA). Normal user extensions may not support it. |
| Call-flow logic | Custom logic is expected to live in 3CX Call Scripts/CFD or in an external application that the PBX calls. |
| Token lifecycle | 3CX invalidates older tokens when a new one is issued for the same client. The integration must avoid multiple competing token issuers. |

### 3.4 Deployment context

The backend is planned to run on **Amazon AWS**. The 3CX PBX is **on-premise**. This creates a hybrid-cloud integration with three network flows:

1. Operator browser → AWS backend (HTTPS/WSS).
2. AWS backend → on-premise 3CX (HTTPS/WSS for Call Control).
3. On-premise 3CX → AWS backend (HTTPS for Call Script callbacks).

Flow 2 is the first thing to validate. If the PBX is not reachable from AWS, the current Call Control integration does not work from AWS. Options include a public 3CX FQDN, a site-to-site VPN, a tunnel, or an on-premise connector.

Flow 3 requires outbound HTTPS from the PBX, DNS, TLS trust, and proxy support if the customer enforces an egress proxy.

Flow 1 requires public TLS, WebSocket support, authentication, WAF, and CORS.

---

## 4. Target operating model

### 4.1 Roles

| Role | Responsibilities |
|---|---|
| Insurance partner | Sends daily case batches, defines its own handling rules (SLA, priority, hours, eligible carbodyshops/operators, announcements) and consumes outcomes/reporting. Sees only its own cases. |
| PDX | Campaign/delivery partner that co-runs outbound activity with the customer. Contract to be defined (list ownership, pacing, outcome write-back, reporting). |
| Customer / policyholder | Receives calls and is the subject of the case. |
| Carbodyshop | Receives the repaired/assessed vehicle; the destination business for the case. Associated with a partner and with eligible operators. |
| Operator | Handles assigned cases, sees the agenda and reminders, accepts/declines calls, makes outbound calls, records dispositions, works the case call thread. Belongs to one or more teams/queues and is eligible for one or more partners. |
| Supervisor | Monitors queues, operators, SLA, callbacks, per-partner volumes and case escalations. |
| Administrator | Manages partners and rules, case intake, operators and schedules, 3CX configuration, permissions and integrations. |
| System | Backend routing engine and scheduler, 3CX queues/scripts, telephony connector, notification fan-out, reporting. |

### 4.2 Channels

- Daily partner case intake (batch file/API; format to be agreed).
- Inbound voice (PSTN/SIP trunk), usually the customer calling about a case.
- Outbound voice (click-to-call, preview/progressive campaigns; PDX involvement to be defined).
- WhatsApp.
- Facebook Messenger.
- Internal notes, reminders and case activity.
- Potentially email/SMS later, but not in the first phase.

### 4.3 Case-centric workspace

The operator works on **cases**, not on raw phone numbers. Each case has:

- partner identity, external case id and partner rule set,
- customer identity and contact data,
- vehicle and claim/incident data,
- carbodyshop and eligibility,
- priority and SLA,
- assigned operator/team,
- agenda, next action and reminders,
- **call thread**: every interaction on the same incident case, in order,
- recordings and transcripts,
- notes and disposition,
- open/closed status.

The frontend mock requirement “the customer called twice and when” is a case-thread requirement. It must include calls handled outside the backend as well (missed, direct, queue, callback), which is why the backend keeps its own interaction ledger and reconciles it with 3CX CDR.

### 4.4 Partner intake and per-partner rules

Each insurance partner has a stable, versioned rule set. At minimum:

| Rule area | Examples |
|---|---|
| Intake | Delivery channel (SFTP/API/S3), file format, schedule, idempotency key, validation rules, rejection policy. |
| Case mapping | Which partner fields map to customer, vehicle, claim and carbodyshop; mandatory fields. |
| Priority/SLA | Priority classes, target first-contact and resolution times, aging/overdue escalation. |
| Ownership | Which carbodyshops and operator teams may handle the case; dedicated operator/customer relationships. |
| Routing | Allowed hours, queue/extension targets, overflow and fallback, caller announcement set. |
| Contact policy | Allowed outbound windows, max attempts, do-not-call, consent flags. |
| Branding | Announcement language and identity presented to the caller. |
| Data | Retention, masking, visibility to supervisors and to the partner. |

Rules are data, not code: versioned, auditable, effective-dated, and testable against a decision table. A partner rule change must not require a deployment.

### 4.5 Operator scheduling and presence

The scheduler is part of the operator workspace and the backend:

- shifts, breaks, appointments and reminders are stored server-side;
- the backend computes availability from schedule + live presence + current interaction + wrap-up;
- a reminder (for example, “call this case at 15:30”) is a server-side scheduled notification, not a browser timer;
- supervisors can reassign cases and override availability;
- 3CX receives the resulting presence/queue state where supported (§8.2), but is not the source of truth for the schedule.

### 4.6 Tenancy model

Phase 1 is **one customer organisation with multiple partner tenants**:

- one 3CX PBX and one operator pool serve all partners;
- partner data is isolated logically by `partner_id` on cases, rules, interactions and reports;
- operator eligibility is explicit (operator ↔ partner/team), not inferred;
- announcements, DIDs and queues may be partner-specific;
- a partner user (future portal) can only read its own data.

A fully separate PBX or database per partner is out of scope, but the model must not preclude it: every partner-scoped row carries `partner_id`, and every query is filtered by the authenticated partner scope.

---

## 5. Functional requirements

### 5.1 Inbound voice

| ID | Requirement |
|---|---|
| FR-IN-01 | The DID must route to a 3CX Call Script (or a queue, depending on the routing mode). |
| FR-IN-02 | The caller must hear an announcement and/or MOH while the routing decision is being made. |
| FR-IN-03 | The PBX queue/script must request the operator consent prompt from the backend. |
| FR-IN-04 | The backend decision must include an ordered list of targets (extension, queue, voicemail) and a fallback. |
| FR-IN-05 | The Call Script must attempt targets in order and report success/failure to the backend. |
| FR-IN-06 | If the backend is unavailable or exceeds the decision deadline, the script must route to a local fallback queue/voicemail. |
| FR-IN-07 | If the caller hangs up, the script and backend must close the interaction and record the outcome. |
| FR-IN-08 | The operator must see an incoming call notification with customer/case context. |
| FR-IN-09 | If the operator is busy or unavailable, the backend must not route to that operator; it must choose the next candidate or queue. |
| FR-IN-10 | The caller must be able to request a callback where the business rules allow it. |

### 5.2 Routing engine

| ID | Requirement |
|---|---|
| FR-RO-01 | The backend is the source of truth for agenda, priorities, customer-to-extension relationships, and routing policy. |
| FR-RO-02 | Routing decisions must be deterministic, auditable, and explainable (reason codes). |
| FR-RO-03 | The routing engine must consider operator availability, current calls, shift/agenda, skills/language, case ownership, priority, and queue load. |
| FR-RO-04 | The engine must support direct-to-extension, queue, fallback queue, voicemail, callback, and reject decisions. |
| FR-RO-05 | The engine must support ordered candidate lists and retry/overflow rules. |
| FR-RO-06 | The engine must be idempotent per call and handle duplicate/retried requests safely. |
| FR-RO-07 | Routing decisions and outcomes must be stored for audit and reporting. |

### 5.3 Operator presence and agenda

| ID | Requirement |
|---|---|
| FR-OP-01 | The backend must maintain operator shifts, breaks, appointments, and availability. |
| FR-OP-02 | The frontend must show the operator’s agenda and current/next activity. |
| FR-OP-03 | The backend must know whether an operator is on an active inbound or outbound call. |
| FR-OP-04 | The system must prevent routing to an operator who is busy, on break, or outside their shift. |
| FR-OP-05 | The operator must be able to set a temporary status (Available/Away/DND) from the frontend where supported. |
| FR-OP-06 | Where 3CX queue status is used, the backend must synchronize it with the agenda and operator status. |
| FR-OP-07 | The system must handle the case where the operator declines or does not answer. |

### 5.4 Outbound voice

| ID | Requirement |
|---|---|
| FR-OUT-01 | The operator must be able to call a customer from a case or agenda item. |
| FR-OUT-02 | The call must originate from the operator’s extension. |
| FR-OUT-03 | The backend must track the call state (ringing, answered, ended) and attach it to the case. |
| FR-OUT-04 | The system must support preview/progressive outbound calling; predictive dialing is a later phase. |
| FR-OUT-05 | The operator must see the customer/case context before the call is placed. |
| FR-OUT-06 | The system must record the outcome and disposition. |

### 5.5 Queue callbacks

| ID | Requirement |
|---|---|
| FR-CB-01 | The caller must be able to request a callback according to policy. |
| FR-CB-02 | 3CX native queue callbacks should be used where possible. |
| FR-CB-03 | The backend must store callback requests and their outcome where 3CX exposes them; otherwise it must use reporting/CDR or a native queue callback. |
| FR-CB-04 | Callback attempts and failures must be visible in reporting and, where possible, the case timeline. |

### 5.6 Call history per case

| ID | Requirement |
|---|---|
| FR-HI-01 | Every inbound, outbound, queue, callback, and missed call must be associated with the correct customer/case. |
| FR-HI-02 | The case timeline must show date/time, direction, duration, queue/extension, operator, outcome, and recording/transcript links. |
| FR-HI-03 | The system must correlate live Call Control events, Call Script events, and historical CDR/reporting records. |
| FR-HI-04 | The system must handle calls that were not routed by the backend (direct, missed, queue overflow). |
| FR-HI-05 | The operator must be able to filter and search history by case, customer, date, operator, and outcome. |

### 5.7 Transcription

| ID | Requirement |
|---|---|
| FR-TR-01 | Calls must be transcribed with timestamps and speaker separation where possible. |
| FR-TR-02 | Transcripts must be linked to the call and case. |
| FR-TR-03 | The operator must be able to read and search transcripts. |
| FR-TR-04 | Recording consent and retention policies must be enforced. |
| FR-TR-05 | Live transcription/agent assist is a later phase and depends on 3CX media capabilities. |

### 5.8 WhatsApp and Facebook

| ID | Requirement |
|---|---|
| FR-CH-01 | Inbound and outbound WhatsApp/Facebook messages must be associated with the correct case. |
| FR-CH-02 | The operator must see the conversation thread in the case workspace. |
| FR-CH-03 | The operator must be able to send messages/templates from the case. |
| FR-CH-04 | Chat routing/assignment must follow the same agenda/priority model where applicable. |
| FR-CH-05 | Compliance requirements (opt-in, 24-hour windows, templates, retention) must be enforced. |

### 5.9 Supervisor and administration

| ID | Requirement |
|---|---|
| FR-SU-01 | Supervisors must see queue status, operator status, active calls, waiting calls, callbacks, and SLA. |
| FR-SU-02 | Supervisors must be able to reassign cases and change priorities. |
| FR-SU-03 | Administrators must manage routing rules, agenda, customers, operators, queues, and permissions. |
| FR-SU-04 | All routing decisions and configuration changes must be auditable. |

### 5.10 Partner intake

| ID | Requirement |
|---|---|
| FR-PI-01 | Each partner has a configured intake channel and schedule; the system ingests its daily case batch automatically. |
| FR-PI-02 | Intake is idempotent: the same partner case (same external id or idempotency key) must not create duplicates on re-delivery. |
| FR-PI-03 | Every ingested record is validated against the partner’s mapping and mandatory fields; rejects are recorded with reasons and reported to the partner/administrator. |
| FR-PI-04 | Ingestion produces an auditable run record: source, counts, duration, errors, and the rule version used. |
| FR-PI-05 | A case carries its partner, external id, carbodyshop, priority, SLA due date and eligibility data from the moment it is created. |
| FR-PI-06 | Partner rules are versioned, effective-dated and testable; changing them does not require a code deployment. |
| FR-PI-07 | The system must support at least one batch delivery mechanism (SFTP/API/S3) and be able to add others without changing the domain. |

### 5.11 Scheduling and reminders

| ID | Requirement |
|---|---|
| FR-SC-01 | The backend stores operator shifts, breaks, appointments and per-case planned activities. |
| FR-SC-02 | The scheduler is the source of truth for operator availability; 3CX presence is derived, not authoritative. |
| FR-SC-03 | The system must generate reminders (for example, a case call due at a given time) and deliver them in real time to the assigned operator. |
| FR-SC-04 | Supervisors can create, move and reassign agenda items; changes are audited. |
| FR-SC-05 | The operator workspace must survive reconnects: after reconnecting it receives the current agenda, presence and any pending notification state. |
| FR-SC-06 | The system must compute overtime/overdue and expose it for routing priority and supervisor views. |

### 5.12 Multi-operator behaviour

| ID | Requirement |
|---|---|
| FR-MO-01 | Each operator has an identity, one or more eligible teams/partners, and an assigned 3CX extension. |
| FR-MO-02 | The backend must track presence (Available/Away/Break/DND/Wrap-up) and the current interaction for every operator. |
| FR-MO-03 | Routing must never target an operator who is unavailable, on another call, outside shift, or not eligible for the case’s partner. |
| FR-MO-04 | Multiple operators must be able to use the workspace concurrently without sharing local state. |
| FR-MO-05 | Supervisor views must show live operator state, active calls, waiting calls and per-partner queues. |
| FR-MO-06 | The system must handle two operators acting on the same case (claim, reassignment, concurrent updates) without losing data. |

### 5.13 Authentication and authorization

| ID | Requirement |
|---|---|
| FR-AU-01 | Operator, supervisor and administrator authentication is delegated to Amazon Cognito; the backend validates Cognito-issued JWTs. |
| FR-AU-02 | Authorization uses roles/groups (operator, supervisor, admin, partner-user later) plus resource scoping by partner/team. |
| FR-AU-03 | The WebSocket tier must require authentication and must not accept anonymous connections. |
| FR-AU-04 | Machine-to-machine callers (3CX Call Script, batch ingestion) must use separate credentials (HMAC/API key or Cognito client credentials), never user tokens. |
| FR-AU-05 | Every API and event must be authorized against the caller’s partner/team scope; cross-partner access must be impossible by construction. |
| FR-AU-06 | Authentication and authorization decisions must be auditable (actor, tenant, action, resource). |

---

## 6. Architecture

### 6.1 Context diagram

```text
┌──────────────────────────────────────┐
│ Operator browser (React)             │
│ - scheduler / agenda / reminders     │
│ - case thread + incoming call        │
│ - Cognito login                      │
└───────────────┬──────────────────────┘
                │ HTTPS REST + WSS (Cognito JWT)
                ▼
┌──────────────────────────────────────────────────────────┐
│ AWS VPC                                                  │
│                                                          │
│  ┌──────────────┐  ┌────────────────┐  ┌──────────────┐  │
│  │ Cognito      │  │ Partner intake │  │ PDX /        │  │
│  │ user pool    │  │ SFTP/API/S3    │  │ campaign     │  │
│  │ groups/scope │  │ daily batches  │  │(contract TBD)│  │
│  └──────┬───────┘  └───────┬────────┘  └──────┬───────┘  │
│         │                  │                  │          │
│         ▼                  ▼                  ▼          │
│  ┌────────────────────────────────────────────────────┐  │
│  │ Contact Center backend                             │  │
│  │ - BFF / REST API                                   │  │
│  │ - realtime gateway (WSS, presence, fan-out)        │  │
│  │ - scheduler / reminders                            │  │
│  │ - routing engine + partner rules                   │  │
│  │ - case and interaction ledger (call thread)        │  │
│  └───────────┬────────────────────────┬───────────────┘  │
│              │                        │                  │
│  ┌───────────▼────────────┐  ┌────────▼───────────────┐  │
│  │ Telephony connector    │  │ Data stores            │  │
│  │ (single active instance│  │ RDS, Redis, SQS, S3,   │  │
│  │  owns 3CX tokens/wss)  │  │ OpenSearch             │  │
│  └───────────┬────────────┘  └────────────────────────┘  │
└──────────────┼───────────────────────────────────────────┘
               │ 3CX Call Control (WSS/HTTPS)
               │ + Call Script callback (HTTPS)
               ▼
┌──────────────────────────────┐
│ On-premise 3CX V20           │
│ - SIP trunk / DID            │
│ - Call Script route point    │
│ - queues / prompts / MOH     │
│ - callbacks / recordings     │
│ - agents / extensions        │
└──────────────────────────────┘
```

### 6.2 Components

| Component | Responsibility |
|---|---|
| 3CX PBX | SIP trunk, call legs, queues, prompts, MOH, callbacks, recordings, agents, extensions. |
| 3CX Call Script | Route point that owns the caller, plays prompt/MOH, calls the backend for a decision, executes `RouteToAsync`, reports outcomes. |
| Telephony connector | Single active service that owns 3CX Call Control sockets and tokens, publishes events, and executes commands. Separating it from the API tier avoids token invalidation and duplicate events. |
| Partner intake | Scheduled ingestion of partner case batches (SFTP/API/S3), validation, mapping and idempotent upsert. Emits ingestion runs and rejects. |
| Routing engine | Business logic: partner rules, schedules, eligibility, priorities, availability, policy, decision API. |
| Scheduler / reminders | Operator shifts, breaks, appointments, per-case activities, due reminders, overdue calculation, delivery via the realtime gateway. |
| BFF / REST API | Operator-facing API: agenda, case thread, outbound call actions, dispositions, supervisor views. |
| Realtime gateway | Authenticated WebSocket fan-out: call events, presence, notifications, prompts. Scales horizontally with a shared backplane. |
| Identity (Cognito) | User pool, groups/roles, token issuance/validation; partner scoping via claims (phase 2 for partner portal). |
| Case database | Partners, rules, cases, ingestion runs, schedules, interactions, routing decisions, dispositions, audit. |
| Recording/transcript store | S3 for recordings and transcripts; OpenSearch for search. |
| STT pipeline | Post-call transcription (AWS Transcribe/Whisper/Google), optional live transcription later. |
| Chat connectors | 3CX Chat API or direct Meta/Twilio integration for WhatsApp/Facebook. |
| Supervisor/analytics | Queue/agent/SLA and per-partner reporting, routing audit, transcript search. |

### 6.3 Inbound voice flow

```text
Caller
  │
  ▼
3CX SIP trunk / DID
  │
  ▼
3CX queue / Call Script (route point)
  ├─ answers the call
  ├─ plays announcement
  ├─ starts MOH
  ├─ POST /api/prompts → backend resolves case + operator
  │       backend computes:
  │         partner → case → priority/SLA → eligible operators
  │         schedule + presence + current load + carbodyshop
  ├─ backend prompts the operator (Accept / Decline)
  ├─ accept → returns the operator extension → 3CX routes the call
  └─ decline/timeout/no operator → queue fallback/voicemail
        │
        ▼
3CX queue or extension
```

The queue/script must keep the caller in prompt/MOH while the operator decides. When the call is finally routed, 3CX connects the caller to the destination.

### 6.4 Outbound voice flow

```text
Operator frontend
  │ POST /v1/calls/outbound {caseId, destination}
  ▼
Backend
  ├─ validates the operator extension and case
  ├─ marks the operator busy
  ├─ sends makecall to 3CX via the telephony connector
  └─ subscribes to call state events
        │
        ▼
3CX rings the operator extension, then the customer
        │
        ▼
Backend updates the interaction and case timeline
```

The operator’s extension is the call origin. The backend must know when the operator is on an outbound call so inbound routing does not target them.

### 6.5 Queue callback flow

Preferred: use 3CX native Queue Callback.

```text
Caller in queue
  ├─ 3CX offers/accepts callback
  ├─ 3CX stores the callback request
  └─ 3CX calls the caller when an agent is available
```

The backend should not reimplement the queue callback engine unless 3CX cannot meet the policy. If the backend needs callback visibility, it must ingest the relevant 3CX reporting/CDR records or use a 3CX-supported callback API if one exists. This is an open integration question.

### 6.6 Chat flow

```text
Customer (WhatsApp/Facebook)
  │
  ▼
3CX native chat integration  ── or ──  backend chat connector
  │                                         │
  └──────────────┬──────────────────────────┘
                 ▼
           Backend case timeline
                 │
                 ▼
           Operator frontend
```

The choice between 3CX-native chat and direct Meta/Twilio integration depends on licensing, API access, and the desired operator experience. It must be decided early because it affects routing, reporting, and compliance.

### 6.7 Data model (conceptual)

```text
Partner (insurance company)
  id, name, status, did(s), branding, retention_policy,
  intake_channel (sftp/api/s3), intake_schedule, default_rule_version

PartnerRule (versioned, effective-dated)
  id, partner_id, version, effective_from, effective_to,
  priority_classes, sla_targets, allowed_hours, eligible_carbodyshops,
  eligible_teams/operators, routing_targets, overflow_policy,
  announcement_set, contact_policy, created_by, approved_by

IngestionRun
  id, partner_id, source, started_at, finished_at,
  received_count, accepted_count, rejected_count, rule_version, status

CaseBatchRecord
  id, ingestion_run_id, partner_id, external_case_id, idempotency_key,
  raw_payload, validation_status, validation_errors, case_id

Customer
  id, name, phone(s), email, language, segment, consent flags

Case
  id, partner_id (insurance_id), external_case_id, customer_id, carbodyshop_id,
  status, priority, sla_due_at, owner_operator_id, team_id,
  subject, vehicle, claim, created_at, closed_at, rule_version

Operator
  id, name, cognito_sub, insurance_id, extension, skills, eligible_partners,
  teams, status, current_interaction_id

Shift / AgendaSlot
  id, operator_id, start_at, end_at, type (shift/break/appointment/case-call),
  case_id (optional), reminder_at, status, notes

OperatorPresence (live, Redis + snapshot)
  operator_id, status (available/away/break/dnd/wrap-up), since,
  current_interaction_id, last_heartbeat_at

Interaction (authoritative local ledger)
  id, partner_id, case_id, customer_id, channel (voice/whatsapp/facebook),
  direction (inbound/outbound), thread_sequence, started_at, ended_at, duration,
  queue, extension, operator_id, outcome, disposition, attempt_no,
  threecx_call_id, threecx_participant_id, threecx_segment_id,
  recording_id, transcript_id, priority,
  source (call-control/cdr/xapi/manual), raw_ref, reconciled_at

Transcript
  id, interaction_id, language, provider, status,
  segments (speaker, start_ms, end_ms, text, confidence),
  full_text, pii_redaction_status

ChatThread / ChatMessage
  thread_id, case_id, partner_id, channel, customer_id, operator_id,
  external_thread_id, message_id, direction, sent_at,
  status, body, attachments

Notification
  id, operator_id, type (incoming-call/reminder/prompt/system),
  case_id, interaction_id, payload, created_at, delivered_at, acked_at, expires_at

AuditEvent
  id, actor, actor_type (user/system/partner), partner_id, action,
  entity, before/after, timestamp, correlation_id
```

The **call thread per case** is not a separate table: it is `Interaction` rows with the same `case_id`, ordered by `thread_sequence`/`started_at`. A thread view exposes the count of attempts, the last outcome, open/closed state and whether any call is currently active. Calls discovered from 3CX CDR that could not be attributed to a case are kept with a nullable `case_id` and a correlation status, so they can be attached later instead of being lost.

**Implementation note (first slice).** The partner is modelled as `Insurance` (`id`, `code`, `name`), and both `CaseFile` and `Operator` carry `insurance_id`. The operator's current extension is a row in `operator_extensions` with `valid_to_utc = NULL`; changing it closes the previous row. `PartnerRule`, `CaseBatchRecord`, `Interaction` and the rest arrive in later slices.

### 6.8 Integration inventory

| Integration | Direction | Protocol | Owner | Status |
|---|---|---|---|---|
| Inbound DID → Call Script | 3CX internal | 3CX routing | 3CX admin | To configure |
| PBX queue/script → backend consent prompt | PBX → backend | HTTPS/JSON | backend | To build |
| backend → 3CX Call Control | AWS → PBX | WSS/HTTPS/OAuth | Telephony connector | Existing, to adapt |
| 3CX queue/prompt/MOH/callback | 3CX internal | 3CX | 3CX admin | Native |
| Operator presence/agenda | backend internal | HTTPS/WSS | backend | To build |
| 3CX agent/queue status | backend → 3CX | XAPI (validate) | Telephony connector | To validate |
| Live call events | 3CX → backend | Call Control WSS | Telephony connector | Existing |
| Historical CDR/reporting | 3CX → backend | XAPI/export/DB (validate) | backend | To validate |
| Recording access | 3CX → backend | XAPI/export (validate) | backend | To validate |
| Transcription | backend → STT | HTTPS | backend | To build |
| WhatsApp/Facebook | 3CX or backend | 3CX Chat API / Meta / Twilio | backend/3CX | To decide |
| Supervisor/reporting | backend internal | HTTPS | backend | To build |
| Partner case intake | Partner → backend | SFTP / HTTPS API / S3 | Partner intake | To design |
| PDX campaigns | PDX ↔ backend | TBD (API/file) | Backend/PDX | To define |
| User authentication | Browser → Cognito → backend | OIDC / JWT | Backend + Cognito | To build (phase 2) |
| Realtime operator channel | Backend → browser | WSS (JWT-authenticated) | Realtime gateway | Existing PoC, to harden |
| Interaction reconciliation | 3CX → backend | XAPI/CDR ingest (scheduled) | Backend | To build |

---

## 7. Routing design

### 7.1 Routing inputs

The routing engine should consider, in this order:

- **partner** of the case and its active rule version (hard constraints: eligibility, hours, SLA class),
- caller identity (phone number, case/customer match),
- case data: carbodyshop, priority, SLA due date, attempt history, thread state,
- assigned operator/team and customer-to-operator relationships,
- operator agenda: shift, break, appointment, reminder due,
- operator presence: Available/Away/DND/Wrap-up, queue login status,
- operator current load: active inbound/outbound call, wrap-up,
- skills/language/segment,
- queue status: waiting calls, SLA, maximum wait,
- channel (voice/chat),
- business rules and overrides,
- time of day, holidays, office hours,
- per-partner fairness and capacity (no partner may starve another),
- fallback policy.

### 7.2 Routing modes

| Mode | Description | Use case |
|---|---|---|
| Direct extension | Route to a specific operator extension. | Dedicated customer/operator relationship, VIP, appointment. |
| Queue | Route to a 3CX queue; 3CX distributes to agents. | Pooled inbound, skills/team routing, overflow. |
| Ordered candidates | Try extension A, then B, then queue C. | Agenda/priority with resilience. |
| Fallback queue | Local 3CX queue if backend is unavailable or no candidate is available. | Reliability. |
| Voicemail | Route to voicemail/announcement. | After hours, full queue, no agents. |
| Callback | 3CX native callback or backend-managed callback. | Customer does not want to wait. |
| Reject | Play an announcement and end the call. | Compliance, blocked caller, capacity. |

### 7.3 Decision response

The backend returns an ordered list of targets. The script attempts them in order. Example:

```json
{
  "decisionId": "dec_01J...",
  "interactionId": "int_01J...",
  "action": "route",
  "announcement": "wait-prompt-1",
  "targets": [
    { "type": "extension", "value": "205", "timeoutSec": 15 },
    { "type": "extension", "value": "201", "timeoutSec": 15 },
    { "type": "queue", "value": "800", "timeoutSec": 120 }
  ],
  "fallback": { "type": "queue", "value": "800" },
  "reasonCode": "CASE_OWNER_BUSY_NEXT_AVAILABLE",
  "ttlSec": 60
}
```

### 7.4 Decision latency and failure handling

- The script plays the announcement/MOH immediately; it does not wait silently.
- The backend must answer within a defined deadline, for example 500 ms to 1 second.
- If the backend is slow, the script may continue MOH and poll a little longer, but must have a hard deadline.
- If the backend is unavailable, the script routes to a **local fallback queue/voicemail** configured in 3CX. The fallback must not depend on AWS.
- If a target fails (busy, no answer, unreachable), the script reports the failure and tries the next target, or asks the backend for a revised decision.
- If all targets fail, the script uses the fallback.
- The backend must be idempotent and handle duplicate callbacks/retries.

### 7.5 Example decision table

| Condition | Decision |
|---|---|
| Customer matched to case, owner 205 on shift and available | Try 205 for 15 s. |
| 205 busy on outbound call | Try next eligible operator 201 for 15 s. |
| 205 and 201 unavailable | Route to queue 800 with priority. |
| VIP customer, owner 205 on shift | Try 205 first; do not overflow before 30 s. |
| Outside office hours | Play closed announcement, offer callback or voicemail. |
| backend timeout/unreachable | Local fallback queue 800. |
| Caller blocked/compliance rule | Play announcement and end call. |

### 7.6 Why not queue pickup

The original idea — put all calls in a queue and pick them from the frontend — is not supported by the 3CX Call Control API:

- queue calls are owned by the queue engine,
- there is no documented pickup API,
- `answer`/`divert`/`routeto` on queue participants commonly fail with `403`,
- the Web Client pickup button is not exposed as an API.

Therefore, the backend should select the **destination** (extension or queue) before the call is routed. Once the call is in a queue, 3CX owns distribution.

---

## 8. Operator presence and agenda

### 8.1 Agenda as the source of truth

The backend owns the agenda:

- shifts and working hours,
- breaks and appointments,
- assigned cases and customers,
- planned outbound calls,
- availability exceptions.

3CX should not be the source of truth for the agenda. 3CX should receive the resulting presence/queue state and execute routing.

### 8.2 Mapping agenda to 3CX

The backend can influence 3CX in several ways, subject to validation:

1. **Queue login/logout** via XAPI:
   - V20 U4+ supports `PATCH /xapi/v1/Users({id})` with `QueueStatus: "LoggedIn"` or `"LoggedOut"`.
   - This appears to be a global queue status, not per-queue.
   - Per-queue login/logout is not clearly exposed in the public API; a commercial add-on may be required.
2. **Agent status** (Available/Away/DND) via XAPI or supported dial codes, if available.
3. **Queue membership** via XAPI, if the design uses static team queues.
4. **Direct extension routing**, where 3CX queue status is less relevant and the extension’s busy state is the main signal.

### 8.3 Busy and refusal

- If the operator is on an active inbound/outbound call, the backend should not route to them.
- 3CX queue settings can also prevent targeting agents on a call, depending on configuration.
- If the operator declines or does not answer:
  - the script’s `RouteToAsync` attempt fails or times out,
  - the backend chooses the next candidate or fallback.
- A true “accept/decline before ringing” UI would require the frontend to control the operator’s device or act as a softphone. That is not part of the current scope and may not be supported by the Call Control API for normal extensions.
- The recommended first-phase UX is: the operator’s 3CX app/phone rings, and the frontend shows the same call with case context. The operator answers or declines on the 3CX client.

### 8.4 Wrap-up and availability

- After a call, the operator may need wrap-up time before receiving another call.
- The backend can model wrap-up and avoid routing to the operator during that period.
- 3CX queue wrap-up time can also be used for queue-routed calls.

---

## 9. Call history and case timeline

### 9.1 Requirement

For each case, the operator must see:

- inbound and outbound calls,
- date/time and duration,
- queue/extension/operator,
- outcome/disposition,
- recording and transcript links,
- WhatsApp/Facebook messages,
- callbacks and missed calls.

Example timeline:

```text
CASE-778 — Customer: Mario Rossi (+39...)
12/11 09:14  Inbound   queue 800 → ext 205  2m 31s  Answered  [recording] [transcript]
12/11 10:02  Outbound  ext 205 → customer    1m 08s  No answer
12/11 10:15  WhatsApp  operator 205          3 messages
12/11 11:40  Inbound   queue 800 → ext 201  4m 12s  Answered  [recording] [transcript]
```

### 9.2 Data sources

| Data | Source | Timing |
|---|---|---|
| Live call events | 3CX Call Control WSS / Call Script events | Real time |
| Routing decisions | Backend | Real time |
| **Authoritative interaction ledger** | Backend (own database) | Real time |
| Historical calls | 3CX CDR/reporting (validate access) | Near real time/batch, for reconciliation |
| Recordings | 3CX recording storage/export (validate) | After call |
| Transcripts | Backend STT pipeline or 3CX native transcription (validate) | After call |
| Chat messages | 3CX Chat API or Meta/Twilio | Real time |
| Dispositions | Operator frontend | At wrap-up |

### 9.3 Correlation

The backend must assign an `interactionId` at call start and propagate it through:

- the Call Script,
- the backend routing decision,
- the telephony connector,
- the case timeline,
- the recording/transcript pipeline.

3CX IDs (`callid`, participant ID, queue, extension, recording ID) must be stored on the interaction. A fallback correlation strategy is needed for calls that are not backend-routed:

- caller number + time window,
- extension + time window,
- CDR unique ID,
- recording file metadata.

### 9.4 Critical question for 3CX

How does the backend obtain **complete historical call data** for all calls, including calls that never reached the backend (direct calls, missed calls, queue-only calls, callbacks)?

Possible mechanisms:

- 3CX CDR output to a database or file,
- XAPI reporting endpoints,
- scheduled report exports,
- a 3CX partner/middleware integration.

This must be validated before committing to the case timeline design.

### 9.5 Local interaction store vs 3CX as the system of record

**Decision: the backend keeps its own interaction ledger; 3CX CDR/reporting is a reconciliation source, not the read model.**

Reasons:

- **Call thread per case.** The product requirement is “all calls about the same incident case, in order”. 3CX has no concept of your case: it has call legs, queues, participants and DNs. Only the backend can attach an interaction to a case, order it in the thread, count attempts and keep the outcome.
- **Completeness.** CDR export/XAPI visibility is unproven (§9.4), may be delayed, paginated or retention-limited. If the timeline depends on it, the operator sees gaps.
- **Query shape.** The workspace needs case-scoped, partner-scoped, agent-scoped queries with dispositions and SLA joins. That is an application schema, not a PBX report.
- **Cross-channel.** WhatsApp/Facebook and manual notes must live in the same thread. 3CX will never own those records.
- **Audit and immutability.** Routing decisions, rule versions and dispositions must be auditable independently of the PBX.
- **Performance and availability.** The ledger must answer while the PBX is unreachable; 3CX must never sit on the read path of the operator UI.
- **Retention.** Partner contracts define retention; the PBX may not.

What the backend stores, and what it does not:

| Data | Owner | Backend stores |
|---|---|---|
| Call signalling/state transitions | 3CX (source), backend (copy) | Normalised interaction + state timeline |
| CDR fields (duration, disposition, DN) | 3CX CDR | Copy, reconciled, plus `source` and `reconciled_at` |
| Recording/transcript media | S3 (copy from 3CX) | Metadata, S3 key, transcript segments |
| Case attachment, thread order, attempt number | Backend | Authoritative |
| Partner rules, SLA, operator schedule | Backend | Authoritative |
| Raw 3CX payloads | 3CX | Optional forensic blob reference for debugging |

**Reconciliation design:**

1. The Call Control connector emits every state change; the backend upserts an `Interaction` keyed by `threecx_call_id`/participant.
2. A scheduled job ingests 3CX CDR (`CallHistoryView`/`ReportCallLogData`) for a rolling window (for example, last 30 days) and matches by call id, participant id, DN and time window.
3. Unmatched CDR rows create interactions with `case_id = null` and a correlation status; a matching rule attaches them later (same customer phone + open case + time window, or operator-confirmed link).
4. Discrepancies (missing calls, duration mismatch) are recorded as reconciliation findings, not silently overwritten.
5. Never write to 3CX from the ledger job; the flow is one-way (3CX → backend) except for explicit telephony commands.

This also answers the “store calls in a local DB for better retrieving?” question: **yes, but store interactions and metadata, not audio.** Audio/recordings stay in 3CX/S3 with references; the backend owns the case thread.

---

## 10. Transcription

### 10.1 Recommended approach

**Phase 1: post-call transcription.**

1. 3CX records the call.
2. backend obtains the recording through a supported 3CX mechanism.
3. backend sends the recording to an STT service (AWS Transcribe, Whisper, Google Speech, etc.).
4. backend stores transcript segments with timestamps and speaker labels.
5. The case timeline links the transcript to the interaction.

This is the most robust approach because it does not require controlling the call media in real time and works for queue-routed calls.

### 10.2 Live transcription

Live transcription/agent assist requires access to the call audio while the call is in progress. 3CX provides a media stream endpoint only for applications directly connected to the call. Queue calls may not be available to the external app for streaming. Options:

- 3CX native AI transcription (if licensed and accessible),
- a supported 3CX media/recording integration,
- a SIPREC or recording-stream integration,
- a later phase after 3CX confirms supported access.

Live transcription should not be assumed in phase 1.

### 10.3 Requirements

- Speaker separation (operator/customer) where possible.
- Timestamps and searchable text.
- Language support (Italian/English).
- PII redaction where required.
- Recording consent announcement and opt-out.
- Retention and deletion policy.
- Access control and audit.
- Encryption at rest and in transit.

---

## 11. WhatsApp and Facebook

### 11.1 Options

**Option A: 3CX native chat integration**

- 3CX handles WhatsApp Business and Facebook Messenger.
- Chats can be routed to queues/agents.
- The backend integrates via the 3CX Chat API/events (validate availability and licensing).
- Pros: unified agent experience, 3CX routing.
- Cons: API limitations, licensing, dependency on 3CX chat features.

**Option B: Direct Meta/Twilio integration in the backend**

- backend connects directly to WhatsApp Cloud API / Facebook Messenger / Twilio.
- backend owns conversation state, templates, and compliance.
- 3CX handles voice only.
- Pros: full control, consistent with backend-owned case timeline.
- Cons: duplicate channel stack, compliance work, another vendor.

### 11.2 Requirements

- Inbound/outbound messages attached to the case.
- Templates and 24-hour window compliance.
- Attachments and media.
- Opt-in/opt-out tracking.
- Agent assignment and queue routing.
- Conversation history and search.
- Supervisor visibility.
- Data retention and audit.

### 11.3 Decision needed

Validate the 3CX Chat API and licensing first. If it can attach chats to cases and expose messages/events, prefer 3CX-native. Otherwise, use direct Meta/Twilio integration and keep 3CX for voice.

---

## 12. Deployment and network

### 12.1 Connectivity matrix

| Flow | Source | Destination | Protocol | Requirements |
|---|---|---|---|---|
| 1 | Operator browser | AWS backend | HTTPS/WSS 443 | Public TLS, WAF, Cognito JWT, CORS, ALB WebSocket support |
| 2 | AWS backend | On-prem 3CX | HTTPS/WSS 443 | PBX reachable from AWS, trusted cert, OAuth |
| 3 | On-prem 3CX Call Script | AWS backend | HTTPS 443 | PBX egress allowed, DNS, TLS trust, proxy support, HMAC |
| 4 | AWS backend | STT/chat providers | HTTPS 443 | Egress, credentials, retries |
| 5 | AWS backend | Case DB/S3/OpenSearch/Redis | AWS internal | VPC/SG/IAM |
| 6 | Partner | Intake (SFTP/S3/API) | SFTP/HTTPS/S3 | Credentials, allowlist, idempotency, schema validation |
| 7 | PDX | Backend | TBD (HTTPS/file) | Contract, credentials, pacing/outcome semantics |
| 8 | Browser | Cognito | HTTPS 443 | User pool, hosted UI or OIDC client, MFA policy |

### 12.2 If the PBX is not reachable from AWS

Options:

1. Public 3CX FQDN with TCP 443 reachable from AWS.
2. Site-to-site VPN between the customer network and AWS.
3. Tunnel (Tailscale/WireGuard/Cloudflare Tunnel).
4. On-premise telephony connector that keeps the 3CX connection local and talks outbound to AWS.

Option 4 is often the most robust for on-prem customers because it avoids exposing the PBX.

### 12.3 If the PBX cannot reach AWS

The Call Script callback cannot work. Options:

- allow outbound HTTPS from the PBX to the AWS endpoint,
- use an on-prem connector that the PBX can reach locally and that talks to AWS outbound,
- keep the routing decision service on-prem.

### 12.4 AWS topology

Recommended for phase 1:

- **ALB** with TLS (ACM) for HTTPS/WSS, WAF and rate limiting in front.
- **ECS/Fargate** (or EC2) for the API + realtime gateway + connector. Long-lived WebSockets and the single active 3CX connector rule out plain Lambda for these tiers.
- **A single active telephony connector** for 3CX sockets and tokens (active/passive with leader election if HA is required).
- **Cognito** user pool with groups (`operator`, `supervisor`, `admin`; `partner-user` later) and short-lived access tokens.
- **RDS** for case data. Engine: **MySQL** (the team's default and what the first Docker slice uses). Do not introduce a second engine, and do not couple this service to the CRM platform's database.
- **ElastiCache/Redis** for presence, pub/sub, SignalR backplane, pending decisions and idempotency keys.
- **SQS + EventBridge** for async events, reconciliation jobs, reminders and transcription jobs.
- **S3** for recordings and transcripts; **OpenSearch** for transcript/message search.
- **Secrets Manager/SSM** for PBX credentials, HMAC keys and provider secrets.
- **CloudWatch, OpenTelemetry/X-Ray, alarms**.
- VPC private subnets, NAT gateway for egress.

Hosting split rule of thumb:

| Workload | Host | Why |
|---|---|---|
| REST API / backend | ECS Fargate (Lambda possible if stateless) | Needs VPC access, EF Core pooling, low latency |
| Realtime gateway (WSS) | ECS Fargate behind ALB (sticky sessions or Redis backplane) | Long-lived connections |
| Telephony connector | ECS Fargate, desired count 1 | 3CX token/socket single-issuer constraint |
| Partner batch intake | EventBridge schedule → SQS → worker (Lambda or ECS task) | Bursty, isolated, retryable |
| Reminders | SQS delay / EventBridge Scheduler → worker | Durable server-side timers |
| CDR reconciliation | Scheduled ECS task or Lambda | Batch |

The telephony connector is deliberately separated because 3CX invalidates older tokens when a new one is issued for the same client. Multiple instances must not each open their own 3CX sockets.

### 12.5 Reliability requirements

- The inbound call flow must not depend on AWS for basic audio. The Call Script plays prompt/MOH locally.
- If AWS is unreachable, the script routes to a local fallback queue/voicemail.
- If the backend is slow, the script uses a hard deadline and fallback.
- If a target fails, the script tries the next target.
- All interactions are logged with correlation IDs.

---

## 13. Non-functional requirements

### 13.1 Availability

- Inbound call routing: target 99.9% availability, excluding carrier/PBX outages.
- backend routing decision: p95 < 500 ms; hard deadline < 2 s.
- Fallback routing must work with AWS unavailable.
- RTO/RPO targets to be agreed for the case database and transcripts.

### 13.2 Performance

- Call setup and routing latency targets.
- WebSocket event delivery targets.
- Transcript generation target (for example, < 5 minutes after call end for short calls).
- Search response targets.

### 13.3 Scalability

- Number of concurrent calls, operators, queues.
- Peak-hour call volume.
- Transcript storage and retention.
- Chat message volume.

### 13.4 Security

- TLS everywhere.
- **Cognito-issued JWT** for all operator/supervisor/admin APIs; validate issuer, audience, signature, expiry, token use.
- Authorization by role/group **and** resource scope (partner, team, own cases). Cross-partner access must be impossible by construction, not by convention.
- **No unauthenticated public WebSocket.** Browsers cannot set an `Authorization` header on `new WebSocket()`, so the accepted patterns are: short-lived single-use ticket issued by the REST API, a secure `HttpOnly` cookie on the same site, or the token in the WebSocket subprotocol. Avoid long-lived tokens in query strings (they leak into logs).
- HMAC/shared secret (or Cognito client credentials) for Call Script ↔ backend; separate credential from user auth.
- Partner intake credentials scoped per partner, with allowlists and schema validation.
- Secrets management (Secrets Manager/SSM), rotation for PBX and HMAC keys.
- Least-privilege IAM; no wildcard S3/SQS policies.
- Audit logs for authn/authz decisions, routing, rule changes and data access.
- WAF, rate limiting, IP allowlists where possible.

### 13.5 Multi-tenancy isolation

- Every partner-scoped table carries `partner_id`; queries are filtered at the repository/EF Core global-query-filter level, not only in controllers.
- The authenticated principal carries the allowed partner scope; a token without a partner scope can only see customer-wide data.
- Supervisor cross-partner views require an explicit role, not just a wider query.
- Background jobs and reconciliation run per partner scope and log the partner id.
- Tests must include negative cases: partner A token reading partner B case, call, report or transcript.
- Announcements/DIDs/queues may be partner-specific, but one PBX serves all partners; the mapping is configuration, not code.

### 13.6 Compliance

- Recording consent and announcement.
- GDPR/data protection.
- Retention and deletion.
- PII redaction in transcripts where required.
- Access control and audit.
- WhatsApp/Facebook platform policies.

### 13.7 Observability

- Structured logs with correlation IDs.
- Metrics: calls, routing decisions, failures, latency, queue depth, callback success, transcript jobs.
- Alarms: backend unavailable, 3CX disconnected, high routing latency, transcription failures.
- Dashboards for operations and supervisors.

### 13.8 Maintainability

- Versioned routing rules.
- Explainable decisions.
- Test coverage for routing policy.
- Configuration changes audited.
- Feature flags for new channels/routing modes.

---

## 14. Risks and mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| backend/AWS unavailable | Incoming calls stuck or dropped | Local prompt/MOH + local fallback queue/voicemail in the Call Script |
| PBX not reachable from AWS | Call Control/outbound calls fail | Public PBX FQDN, VPN/tunnel, or on-prem connector |
| PBX cannot reach AWS | Call Script callback fails | Egress allowlist, proxy support, on-prem connector |
| 3CX token invalidation | Multiple backend instances break calls | Single active telephony connector; leader election |
| Queue/agent status API limits | Agenda cannot drive 3CX routing | Use direct extension routing, global QueueStatus, or validate per-queue API |
| No complete CDR access | Case timeline missing calls | Validate XAPI/CDR/export; add middleware if needed |
| No transcript API/recording access | Transcription blocked | Post-call recording export + external STT; validate 3CX recording access |
| Live transcription unsupported | Agent assist delayed | Defer to later phase; use 3CX native transcription if available |
| Chat API limits | WhatsApp/Facebook integration incomplete | Choose 3CX-native vs direct Meta/Twilio early |
| Operator accept/decline UX | Frontend cannot control the phone | Use 3CX client ring + frontend notification; document limitation |
| Per-operator queues | Poor distribution/efficiency | Prefer team/skill queues, priorities, overflow |
| Routing rules undefined | Rework and delays | Discovery phase; decision table; sign-off |
| Security exposure on AWS | Unauthorized calls/data access | Auth, WAF, HMAC, least privilege, audits |
| Partner batch is late/malformed | Cases missing for the day, SLA starts wrong | Schema validation, ingestion run reports, reject queue, alerting, manual upload fallback |
| Cross-partner data leak | Contractual/compliance breach | Partner scoping in repository layer, negative tests, audit |
| WebSocket left unauthenticated | Data exposure, call control abuse | Cognito JWT + ticket/cookie, reject on missing scope, WAF |
| Schedule/presence drift | Calls routed to unavailable operators | Server-side presence + heartbeat, 3CX status reconciliation, fallback queue |
| Two systems of record for calls | Divergent timelines, lost history | Backend ledger authoritative; 3CX reconciliation job; findings report |
| PDX responsibility undefined | Duplicate/conflicting outbound campaigns | Written contract on list ownership, pacing, outcome write-back early |
| Rule sprawl per partner | Unmaintainable, untestable routing | Versioned data-driven rules, decision-table tests, approval workflow |

---

## 15. Open questions and decisions required

### 15.1 Questions for 3CX

1. What is the supported architecture for an AWS-hosted external application with an on-premise 3CX V20 PBX?
2. Is the PBX expected to have a public FQDN, or do you support VPN/tunnel/connector designs?
3. What are the exact capabilities of Call Scripts for outbound HTTP:
   - `HttpClient` support,
   - proxy configuration,
   - TLS trust and certificate requirements,
   - timeout and cancellation behavior,
   - retry/concurrency limits.
4. Can a Call Script cancel or retry `RouteToAsync` when an operator declines or does not answer?
5. Is there a supported API to pick/answer a queued call on a chosen extension? If not, confirm the limitation.
6. Can an external application control queue participants with `answer`/`routeto`, and under what conditions?
7. How can an external system obtain complete historical call data (CDR/reporting) for all calls, including missed/direct/queue/callback calls?
8. How can an external system access recordings and transcripts?
9. Does 3CX AI transcription expose transcripts via API/export, or only in the Web Client?
10. What is the 3CX Chat API support for WhatsApp/Facebook, and what licensing is required?
11. Does XAPI support per-queue login/logout, or only global `QueueStatus`?
12. What is the recommended way to synchronize operator presence/agent status from an external system?
13. What licensing/edition is required for Call Scripts, CFD, Call Control, skills-based routing, recording, and transcription?
14. What are the support boundaries for custom Call Scripts and external integrations?
15. Is there a reference architecture or partner program for this type of contact-center integration?

### 15.2 Decisions for the customer

1. Routing policy: which conditions are native 3CX (queue/skill/priority) and which are backend-only?
2. Queue model: team/skill queues vs per-operator queues, and per-partner vs shared queues.
3. Operator acceptance model: answer on 3CX client vs in-app accept/decline.
4. Callback policy: native 3CX callback vs backend-managed callback.
5. Transcription: post-call only vs live; provider; retention; consent.
6. WhatsApp/Facebook: 3CX-native vs direct Meta/Twilio.
7. AWS deployment: public PBX access vs VPN/tunnel vs on-prem connector.
8. Data retention and privacy policy per partner.
9. Reporting/SLA definitions, including per-partner visibility.
10. Phase 1 scope and acceptance criteria.
11. **Partner onboarding:** which partners in phase 1, batch format, delivery mechanism, validation rules and who fixes rejects.
12. **PDX contract:** who owns the dialing list, pacing, attempt policy, outcome write-back, and campaign reporting.
13. **Tenancy:** single database with `partner_id` isolation (recommended) vs schema/database per partner.
14. **Backend platform:** adopt the existing .NET/MyCarSafe platform (recommended) vs keep/extend the Node PoC.
15. **Database engine:** Aurora MySQL (align with the existing platform) vs PostgreSQL.
16. **Realtime transport:** SignalR vs raw WebSocket vs API Gateway WebSocket; hosting and backplane.
17. **Cognito integration:** user pool ownership, IdP federation, group mapping, MFA policy, token lifetime.
18. **Call thread correlation:** can 3CX attach our `caseId`/`partnerId` (participant/party data or CRM integration), or is time-window/phone matching the only option?

---

## 16. Phased roadmap

Estimates are indicative and depend on 3CX validation, licensing, and customer decisions.

### Phase 0 — Discovery and validation (2–4 weeks)

- Network diagram and connectivity tests:
  - AWS → PBX,
  - PBX → AWS,
  - TLS, DNS, proxy.
- Call Script proof of concept:
  - prompt + MOH,
  - HTTP call to the backend,
  - `RouteToAsync` to extension/queue,
  - fallback behavior.
- Validate 3CX APIs:
  - Call Control events,
  - XAPI queue status,
  - CDR/reporting access,
  - recording access,
  - Chat API,
  - whether case/partner identifiers can be attached to a call.
- **Partner discovery:** pick the phase-1 partners, agree batch format/delivery/validation, write the per-partner rule set.
- **PDX workshop:** division of responsibility, list ownership, pacing, outcome write-back.
- **Platform decisions:** backend language/repo (see companion plan), database engine, Cognito user pool and group model, realtime transport.
- Confirm licensing and support boundaries.
- Finalize routing requirements and the decision table.

### Phase 1 — Platform foundation: partners, intake, schedules, multi-operator (6–8 weeks)

- Backend foundation in the chosen platform: persistence, migrations, configuration, observability.
- Partner, rule-set and case model with `partner_id` isolation.
- Daily batch intake: one channel, idempotency, validation, ingestion runs, rejects.
- Operator model: identities, extensions, teams, partner eligibility.
- Scheduler: shifts, breaks, appointments, case activities, reminders (server-side).
- Presence service and realtime gateway (authenticated WebSocket).
- Case thread read model from the local interaction ledger.
- Outbound click-to-call per operator (reuse the PoC Call Control logic).
- Auth-ready API (Cognito validation may land in the next phase; the seam must exist).
- Audit and observability from day one.

While the connector is still in Node, the .NET API calls it through an internal command boundary (queue or private HTTP); only that one process authenticates to 3CX. This keeps Phase 1 shippable without waiting for the connector port.

**Exit criteria:** N operators can log in, see their agenda and their cases, place outbound calls from their own extension, see the case thread, and receive a reminder; a partner batch is ingested idempotently; no cross-partner data is visible.

### Phase 2 — Inbound routing, realtime, supervisor (4–6 weeks)

- 3CX queue/Call Script + operator consent prompt, with prompt/MOH and local fallback.
- Direct extension and queue routing driven by partner rules + schedule + presence.
- Incoming-call notification with case context, push and reconnect-safe.
- Busy/refusal/overflow behaviour.
- Cognito authentication end-to-end (REST + WebSocket ticket).
- Supervisor view: operators, active calls, waiting calls, per-partner queues, SLA.
- CDR reconciliation job and mismatch report.
- History search by case, customer, partner, operator, date, outcome.

### Phase 3 — Outbound campaigns, callbacks, dispositions (4–6 weeks)

- Preview/progressive outbound and PDX integration per the agreed contract.
- Attempt policy, call windows, do-not-call per partner.
- Native queue callbacks and reporting.
- Dispositions and per-partner reporting.
- Complete case thread including calls not routed by the backend.

### Phase 4 — Transcription and QA (4–6 weeks)

- Post-call recording ingestion.
- STT pipeline and transcript storage/search.
- Transcript UI in the case timeline.
- Consent/retention controls.
- QA/search features.

### Phase 5 — WhatsApp/Facebook (4–6 weeks)

- Channel decision and integration.
- Case thread chat messages.
- Templates, attachments, compliance.
- Routing/assignment for chats.
- Supervisor visibility.

### Phase 6 — Advanced (later)

- Live transcription/agent assist.
- Predictive dialing.
- Advanced WFM and forecasting.
- Skills-based routing enhancements.
- Analytics and AI summaries.
- Partner self-service portal.
- Multi-region/HA expansion.

---

## 17. Acceptance criteria

### 17.1 Inbound routing

- Caller hears announcement/MOH within the target time.
- backend decision is returned within target or fallback is applied.
- Direct extension and queue routing work.
- No-answer/busy/refusal moves to the next candidate or fallback.
- Caller hangup and call end are recorded correctly.
- No call is stuck when AWS/backend is unavailable.

### 17.2 Operator workspace

- Operator sees agenda and current case.
- Incoming call notification shows customer/case context.
- Operator can see previous calls and durations for the case.
- Operator can open recordings/transcripts.
- Operator can start an outbound call from the case.
- Operator can set availability/status.

### 17.3 History and transcription

- Calls not routed by the backend appear in the case timeline (missed/direct/queue).
- Transcripts are linked to the correct call and case.
- Search works across transcripts/messages.
- Retention and consent rules are enforced.

### 17.4 Chat

- Inbound/outbound WhatsApp/Facebook messages are attached to the case.
- The operator can reply from the case.
- Templates/compliance rules are enforced.

### 17.5 Operations

- Dashboards and alarms exist.
- Routing decisions are auditable.
- Security review passed.
- Backup/restore and DR tested.
- Runbooks for backend/AWS/3CX outages.

### 17.6 Partner intake and tenancy

- A partner batch is ingested with a recorded run (counts, errors, rule version).
- Re-delivering the same batch does not create duplicates or duplicate calls.
- Invalid records are rejected with reasons and visible to the administrator.
- A partner-scoped user cannot read another partner’s cases, calls, reports or transcripts (tested negative cases).
- A partner rule change takes effect without a deployment and is auditable.

### 17.7 Multi-operator and realtime

- Two or more operators work concurrently with independent agendas, presence and call state.
- An inbound call is routed only to an eligible, available operator, or to the documented fallback.
- The operator receives the incoming notification and case context within the latency target.
- After a network drop and reconnect, the workspace restores agenda, presence and pending notifications without duplicate calls.
- Supervisors see live operator and queue state.
- The WebSocket rejects unauthenticated or cross-tenant connections.

---

## 18. Appendices

### B. 3CX capabilities summary

| Capability | 3CX native | Call Control API | Call Script | Notes |
|---|---|---|---|---|
| Prompt/MOH | Yes | No | Yes | Use Call Script or queue. |
| Queue distribution | Yes | No | No | Queue engine owns calls. |
| Queue callback | Yes | Unclear | No | Validate reporting/visibility. |
| Pick queue call from app | No | No | No | Not supported. |
| Route to extension/queue | Yes | `routeto` on route point | `RouteToAsync` | Script is the supported path for custom decisions. |
| Agent status/queue login | Yes | XAPI (global) | No | Per-queue login needs validation. |
| Live call events | Yes | Yes | No | Call Control WSS. |
| Recording | Yes | No (validate) | No | Access via recording/export. |
| Transcription | Yes (AI edition) | No (validate) | No | Validate API/export. |
| WhatsApp/Facebook | Yes (native chat) | Chat API (validate) | No | Decide native vs direct. |
| Call history/CDR | Yes | Validate | No | Need complete ingestion. |

### C. Glossary

- **BFF** — Backend for Frontend; the operator-facing layer that shapes the API for the workspace.
- **Telephony connector** — single active service that owns 3CX tokens, Call Control sockets and command execution.
- **Partner** — an insurance company that sends cases and defines its own rules. Logically isolated tenant.
- **Case thread** — all interactions (calls, messages, notes) attached to the same incident case, in order.
- **Call Script** — 3CX V20 C# route-point script executed by the PBX.
- **CFD** — 3CX Call Flow Designer.
- **Route Point** — a 3CX system extension that can receive and route calls.
- **Queue** — 3CX call distribution engine with agents, prompts, MOH, callbacks.
- **MOH** — Music on Hold.
- **CDR** — Call Detail Record.
- **XAPI** — 3CX Configuration API.
- **STT** — Speech-to-Text.
- **SLA** — Service Level Agreement.
- **WFM** — Workforce Management.
- **UACSTA** — 3CX device type that supports direct call control.

### D. References

- 3CX Call Control API: https://www.3cx.com/docs/call-control-api/
- 3CX Call Control API endpoints: https://www.3cx.com/docs/call-control-api-endpoints/
- 3CX Call Queues & Ring Groups: https://www.3cx.com/docs/manual/call-center-queues/
- 3CX Call Processing Scripts: https://www.3cx.com/docs/manual/call-processing-script/
- 3CX Queue Status: https://www.3cx.com/docs/pbx-queue-status/
- 3CX Call Flow Designer: https://www.3cx.com/docs/manual/call-flow-designer/
- 3CX AI transcription: https://www.3cx.com/docs/manual/
- 3CX Live Chat / WhatsApp / Facebook: https://www.3cx.com/docs/manual/live-chat/

---

## Document control

| Item | Value |
|---|---|
| Version | 0.2 |
| Status | Draft for discussion |
| Owner | Engineering |
| Next review | After partner/PDX discovery and 3CX validation workshop |
| Changes | v0.2 — reframed as a multi-operator, multi-partner case gateway: added partner intake and per-partner rules, scheduling/reminders, multi-operator presence, Cognito auth requirements, local interaction ledger + call thread (replacing PBX-as-read-model), tenancy isolation, authenticated WebSockets, updated AWS topology, resequenced roadmap and acceptance criteria. v0.1 — initial requirements/architecture draft. |
