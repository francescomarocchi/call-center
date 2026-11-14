# Contact Center Requirements and Architecture

**Status:** Draft for discussion  
**Date:** 2026-11-11  
**Audience:** Customer stakeholders, 3CX account team/partner, engineering  
**Scope:** Inbound and outbound voice, operator workspace, agenda-driven routing, call history, transcription, WhatsApp/Facebook, AWS-hosted BFF with on-premise 3CX

---

## 1. Executive summary

The customer is building a real contact center on top of an on-premise 3CX V20 PBX. The existing application is a dialer plus a BFF that uses the 3CX Call Control API for outbound calls and simple inbound call notifications. The current inbound flow answers the caller on a 3CX Route Point and waits for an operator to choose an extension; the caller hears silence during that wait.

The target operating model is different:

- The **BFF owns the business logic**: operator agenda, customer-to-extension relationships, priorities, availability, case ownership, and routing decisions.
- **3CX owns the media and telephony**: call legs, prompts, Music on Hold, queues, callbacks, recordings, and the final routing execution.
- The **frontend is the operator workspace**: agenda, case timeline, incoming call notification, outbound call guidance, history, transcripts, and chat.
- **3CX Call Scripts** are the bridge for routing decisions that cannot be expressed natively in 3CX. The PBX script asks the BFF where to route the call; the BFF answers; the script routes the call.

The previous blocker — picking a queued call from the application and choosing an extension manually — is no longer a central requirement. Native 3CX queues can handle distribution, prompts, MOH, callbacks, and agent selection. The BFF decides **which queue or extension** a call should go to, based on customer data and agenda.

The main architectural risk is no longer the Call Control API itself. It is the integration surface around it:

- how the BFF and 3CX communicate in both directions,
- which 3CX events and data are available for call history and transcription,
- how operator presence and queue status are synchronized,
- how the AWS-hosted BFF reaches an on-premise PBX, and how the PBX reaches the BFF,
- which parts of the design 3CX supports as a reference architecture.

This document defines the requirements, the proposed architecture, the integration contracts, the open questions, and a phased roadmap.

---

## 2. Goals, non-goals, and success criteria

### 2.1 Goals

1. Callers always hear a prompt and/or Music on Hold while waiting; never silence.
2. Routing is driven by BFF business logic:
   - operator agenda and shifts,
   - customer-to-extension relationships,
   - priority and SLA,
   - operator availability and current workload,
   - case ownership and language/skill requirements.
3. The operator has a case-centric workspace with:
   - current customer and case context,
   - call history per case (inbound and outbound, date/time, duration, operator, outcome),
   - recordings and transcripts,
   - WhatsApp/Facebook conversations,
   - agenda and next actions.
4. Inbound calls can be routed to:
   - a specific extension,
   - a queue,
   - a fallback queue/voicemail,
   - a callback flow,
   - or rejected with an appropriate announcement.
5. Outbound calls can be initiated from the case/agenda, using the operator’s extension.
6. The system degrades gracefully if the BFF, AWS, or the network is unavailable.
7. The solution is operable, secure, auditable, and supportable by 3CX and the customer.

### 2.2 Non-goals (for the first phase)

- Building a softphone or media stack inside the BFF.
- Controlling queue legs or picking queue calls from the frontend.
- Predictive dialing with answering-machine detection.
- Full workforce management (WFM) optimization.
- Replacing 3CX recording, queue reporting, or native chat unless required.

### 2.3 Success criteria

- Caller hears audio within a defined target (for example, less than 2 seconds after the call is answered by the PBX).
- BFF routing decision is returned within a defined target (for example, p95 < 500 ms) or a fallback is applied.
- No call is left in silence or stuck because the BFF is slow or unavailable.
- The operator sees the complete case timeline, including previous calls and transcripts.
- Transcripts are available within a defined time after call end.
- WhatsApp/Facebook messages are attached to the correct case.
- The solution passes security, privacy, and operational readiness reviews.

---

## 3. Current state and constraints

### 3.1 Current solution

The current application:

- runs a Node/Express BFF with a WebSocket endpoint for the dialer,
- obtains an OAuth token from 3CX,
- opens Call Control WebSockets to the PBX,
- places outbound calls with `/callcontrol/{extension}/makecall`,
- listens for incoming calls on the service-principal DN (`PBX_APP_DN`, normally `a21`),
- sends `incoming-call` events to the frontend,
- routes an incoming call with `/callcontrol/a21/participants/{id}/routeto` after the operator chooses an extension.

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

The BFF is planned to run on **Amazon AWS**. The 3CX PBX is **on-premise**. This creates a hybrid-cloud integration with three network flows:

1. Operator browser → AWS BFF (HTTPS/WSS).
2. AWS BFF → on-premise 3CX (HTTPS/WSS for Call Control).
3. On-premise 3CX → AWS BFF (HTTPS for Call Script callbacks).

Flow 2 is the first thing to validate. If the PBX is not reachable from AWS, the current Call Control integration does not work from AWS. Options include a public 3CX FQDN, a site-to-site VPN, a tunnel, or an on-premise connector.

Flow 3 requires outbound HTTPS from the PBX, DNS, TLS trust, and proxy support if the customer enforces an egress proxy.

Flow 1 requires public TLS, WebSocket support, authentication, WAF, and CORS.

---

## 4. Target operating model

### 4.1 Roles

| Role | Responsibilities |
|---|---|
| Customer | Receives calls, chats, callbacks, and outbound contacts. |
| Operator | Handles assigned cases, sees the agenda, accepts/declines calls, makes outbound calls, writes dispositions, uses transcripts and chat. |
| Supervisor | Monitors queues, operators, SLA, callbacks, and case escalations. |
| Administrator | Manages 3CX, BFF configuration, routing rules, users, permissions, and integrations. |
| System | BFF routing engine, 3CX queues/scripts, transcription pipeline, chat connectors, reporting. |

### 4.2 Channels

- Inbound voice (PSTN/SIP trunk).
- Outbound voice (click-to-call, preview/progressive campaigns).
- WhatsApp.
- Facebook Messenger.
- Internal notes and case activity.
- Potentially email/SMS later, but not in the first phase.

### 4.3 Case-centric workspace

The operator works on **cases**, not on raw phone numbers. Each case has:

- customer identity and contact data,
- priority and SLA,
- assigned operator/team,
- agenda and next action,
- interaction history (calls, chats, callbacks, voicemails),
- recordings and transcripts,
- notes and disposition,
- open/closed status.

The frontend mock requirement “the customer called twice and when” is a case timeline requirement. It must include calls handled outside the BFF as well (missed, direct, queue, callback), otherwise the history is incomplete.

---

## 5. Functional requirements

### 5.1 Inbound voice

| ID | Requirement |
|---|---|
| FR-IN-01 | The DID must route to a 3CX Call Script (or a queue, depending on the routing mode). |
| FR-IN-02 | The caller must hear an announcement and/or MOH while the routing decision is being made. |
| FR-IN-03 | The Call Script must register the call with the BFF and request a routing decision. |
| FR-IN-04 | The BFF decision must include an ordered list of targets (extension, queue, voicemail) and a fallback. |
| FR-IN-05 | The Call Script must attempt targets in order and report success/failure to the BFF. |
| FR-IN-06 | If the BFF is unavailable or exceeds the decision deadline, the script must route to a local fallback queue/voicemail. |
| FR-IN-07 | If the caller hangs up, the script and BFF must close the interaction and record the outcome. |
| FR-IN-08 | The operator must see an incoming call notification with customer/case context. |
| FR-IN-09 | If the operator is busy or unavailable, the BFF must not route to that operator; it must choose the next candidate or queue. |
| FR-IN-10 | The caller must be able to request a callback where the business rules allow it. |

### 5.2 Routing engine (BFF)

| ID | Requirement |
|---|---|
| FR-RO-01 | The BFF is the source of truth for agenda, priorities, customer-to-extension relationships, and routing policy. |
| FR-RO-02 | Routing decisions must be deterministic, auditable, and explainable (reason codes). |
| FR-RO-03 | The routing engine must consider operator availability, current calls, shift/agenda, skills/language, case ownership, priority, and queue load. |
| FR-RO-04 | The engine must support direct-to-extension, queue, fallback queue, voicemail, callback, and reject decisions. |
| FR-RO-05 | The engine must support ordered candidate lists and retry/overflow rules. |
| FR-RO-06 | The engine must be idempotent per call and handle duplicate/retried requests safely. |
| FR-RO-07 | Routing decisions and outcomes must be stored for audit and reporting. |

### 5.3 Operator presence and agenda

| ID | Requirement |
|---|---|
| FR-OP-01 | The BFF must maintain operator shifts, breaks, appointments, and availability. |
| FR-OP-02 | The frontend must show the operator’s agenda and current/next activity. |
| FR-OP-03 | The BFF must know whether an operator is on an active inbound or outbound call. |
| FR-OP-04 | The system must prevent routing to an operator who is busy, on break, or outside their shift. |
| FR-OP-05 | The operator must be able to set a temporary status (Available/Away/DND) from the frontend where supported. |
| FR-OP-06 | Where 3CX queue status is used, the BFF must synchronize it with the agenda and operator status. |
| FR-OP-07 | The system must handle the case where the operator declines or does not answer. |

### 5.4 Outbound voice

| ID | Requirement |
|---|---|
| FR-OUT-01 | The operator must be able to call a customer from a case or agenda item. |
| FR-OUT-02 | The call must originate from the operator’s extension. |
| FR-OUT-03 | The BFF must track the call state (ringing, answered, ended) and attach it to the case. |
| FR-OUT-04 | The system must support preview/progressive outbound calling; predictive dialing is a later phase. |
| FR-OUT-05 | The operator must see the customer/case context before the call is placed. |
| FR-OUT-06 | The system must record the outcome and disposition. |

### 5.5 Queue callbacks

| ID | Requirement |
|---|---|
| FR-CB-01 | The caller must be able to request a callback according to policy. |
| FR-CB-02 | 3CX native queue callbacks should be used where possible. |
| FR-CB-03 | The BFF must store callback requests and their outcome where 3CX exposes them; otherwise it must use reporting/CDR or a native queue callback. |
| FR-CB-04 | Callback attempts and failures must be visible in reporting and, where possible, the case timeline. |

### 5.6 Call history per case

| ID | Requirement |
|---|---|
| FR-HI-01 | Every inbound, outbound, queue, callback, and missed call must be associated with the correct customer/case. |
| FR-HI-02 | The case timeline must show date/time, direction, duration, queue/extension, operator, outcome, and recording/transcript links. |
| FR-HI-03 | The system must correlate live Call Control events, Call Script events, and historical CDR/reporting records. |
| FR-HI-04 | The system must handle calls that were not routed by the BFF (direct, missed, queue overflow). |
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

---

## 6. Architecture

### 6.1 Context diagram

```text
┌──────────────────────────────┐
│ Operator browser             │
│ - agenda                     │
│ - case timeline              │
│ - incoming call notification │
│ - transcripts / chat         │
└──────────────┬───────────────┘
               │ HTTPS / WSS
               ▼
┌──────────────────────────────┐
│ AWS VPC                      │
│                              │
│  ┌────────────────────────┐  │
│  │ API / WebSocket tier   │  │
│  │ (stateless, scalable)  │  │
│  └───────────┬────────────┘  │
│              │               │
│  ┌───────────▼────────────┐  │
│  │ Routing engine / BFF   │  │
│  │ agenda, priorities,    │  │
│  │ relationships, policy  │  │
│  └───────────┬────────────┘  │
│              │               │
│  ┌───────────▼────────────┐  │
│  │ Telephony connector    │  │
│  │ (single active instance│  │
│  │  for 3CX sockets)      │  │
│  └───────────┬────────────┘  │
│              │               │
│  ┌───────────▼────────────┐  │
│  │ Data stores            │  │
│  │ RDS/Aurora, S3, Redis, │  │
│  │ OpenSearch, SQS        │  │
│  └────────────────────────┘  │
└──────────────┬───────────────┘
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
| 3CX Call Script | Route point that owns the caller, plays prompt/MOH, calls the BFF for a decision, executes `RouteToAsync`, reports outcomes. |
| Telephony connector | Single active service that owns 3CX Call Control sockets and tokens, publishes events, and executes commands. Separating it from the API tier avoids token invalidation and duplicate events. |
| Routing engine / BFF | Business logic: agenda, priorities, relationships, availability, policy, decision API. |
| API / WebSocket tier | Stateless operator-facing API and WebSocket fan-out. |
| Case database | Customers, cases, interactions, routing decisions, dispositions, audit. |
| Recording/transcript store | S3 for recordings and transcripts; OpenSearch for search. |
| STT pipeline | Post-call transcription (AWS Transcribe/Whisper/Google), optional live transcription later. |
| Chat connectors | 3CX Chat API or direct Meta/Twilio integration for WhatsApp/Facebook. |
| Supervisor/analytics | Queue/agent/SLA reporting, routing audit, transcript search. |

### 6.3 Inbound voice flow

```text
Caller
  │
  ▼
3CX SIP trunk / DID
  │
  ▼
3CX Call Script (route point)
  ├─ answers the call
  ├─ plays announcement
  ├─ starts MOH
  ├─ POST /v1/callflow/calls  → BFF registers interaction
  ├─ GET  /v1/callflow/calls/{id}/decision
  │       BFF computes:
  │         customer → case → priority → operator/queue
  │         agenda + availability + relationships
  ├─ receives ordered targets
  ├─ RouteToAsync(target[0])
  │     ├─ success → report routed
  │     └─ failure → report failure, try target[1]
  └─ if no target succeeds → fallback queue/voicemail
        │
        ▼
3CX queue or extension
```

The script must keep the caller in prompt/MOH while it waits and while it retries targets. When the call is finally routed, 3CX connects the caller to the destination.

### 6.4 Outbound voice flow

```text
Operator frontend
  │ POST /outbound/call {caseId, destination}
  ▼
BFF
  ├─ validates the operator extension and case
  ├─ marks the operator busy
  ├─ sends makecall to 3CX via the telephony connector
  └─ subscribes to call state events
        │
        ▼
3CX rings the operator extension, then the customer
        │
        ▼
BFF updates the interaction and case timeline
```

The operator’s extension is the call origin. The BFF must know when the operator is on an outbound call so inbound routing does not target them.

### 6.5 Queue callback flow

Preferred: use 3CX native Queue Callback.

```text
Caller in queue
  ├─ 3CX offers/accepts callback
  ├─ 3CX stores the callback request
  └─ 3CX calls the caller when an agent is available
```

The BFF should not reimplement the queue callback engine unless 3CX cannot meet the policy. If the BFF needs callback visibility, it must ingest the relevant 3CX reporting/CDR records or use a 3CX-supported callback API if one exists. This is an open integration question.

### 6.6 Chat flow

```text
Customer (WhatsApp/Facebook)
  │
  ▼
3CX native chat integration  ── or ──  BFF chat connector
  │                                         │
  └──────────────┬──────────────────────────┘
                 ▼
           BFF case timeline
                 │
                 ▼
           Operator frontend
```

The choice between 3CX-native chat and direct Meta/Twilio integration depends on licensing, API access, and the desired operator experience. It must be decided early because it affects routing, reporting, and compliance.

### 6.7 Data model (conceptual)

```text
Customer
  id, name, phone(s), email, language, segment, consent flags

Case
  id, customer_id, status, priority, owner_operator_id,
  subject, created_at, closed_at, sla_due_at

AgendaSlot
  id, operator_id, start_at, end_at, type (shift/break/appointment),
  case_id (optional), notes

Operator
  id, name, extension, skills, queues, status, current_activity

Interaction
  id, case_id, customer_id, channel (voice/whatsapp/facebook),
  direction (inbound/outbound), started_at, ended_at, duration,
  queue, extension, operator_id, outcome, disposition,
  threecx_call_id, threecx_participant_id, callflow_call_id,
  recording_id, transcript_id, priority, routing_decision_id

RoutingDecision
  id, interaction_id, decided_at, inputs_hash, reason_code,
  targets (ordered), chosen_target, fallback, decided_by (BFF/agent/3CX)

Transcript
  id, interaction_id, language, provider, status,
  segments (speaker, start_ms, end_ms, text, confidence),
  full_text, pii_redaction_status

ChatThread / ChatMessage
  thread_id, case_id, channel, customer_id, operator_id,
  external_thread_id, message_id, direction, sent_at,
  status, body, attachments

AuditEvent
  id, actor, action, entity, before/after, timestamp, correlation_id
```

### 6.8 Integration inventory

| Integration | Direction | Protocol | Owner | Status |
|---|---|---|---|---|
| Inbound DID → Call Script | 3CX internal | 3CX routing | 3CX admin | To configure |
| Call Script → BFF routing decision | PBX → AWS | HTTPS/JSON | BFF | To build |
| BFF → 3CX Call Control | AWS → PBX | WSS/HTTPS/OAuth | Telephony connector | Existing, to adapt |
| 3CX queue/prompt/MOH/callback | 3CX internal | 3CX | 3CX admin | Native |
| Operator presence/agenda | BFF internal | HTTPS/WSS | BFF | To build |
| 3CX agent/queue status | BFF → 3CX | XAPI (validate) | Telephony connector | To validate |
| Live call events | 3CX → BFF | Call Control WSS | Telephony connector | Existing |
| Historical CDR/reporting | 3CX → BFF | XAPI/export/DB (validate) | BFF | To validate |
| Recording access | 3CX → BFF | XAPI/export (validate) | BFF | To validate |
| Transcription | BFF → STT | HTTPS | BFF | To build |
| WhatsApp/Facebook | 3CX or BFF | 3CX Chat API / Meta / Twilio | BFF/3CX | To decide |
| Supervisor/reporting | BFF internal | HTTPS | BFF | To build |

---

## 7. Routing design

### 7.1 Routing inputs

The BFF routing engine should consider:

- caller identity (phone number, CRM match),
- customer/case data and priority,
- assigned operator/team and customer-to-extension relations,
- operator agenda: shift, break, appointment, availability,
- operator presence: Available/Away/DND, queue login status,
- operator current load: active inbound/outbound call, wrap-up,
- skills/language/segment,
- queue status: waiting calls, SLA, maximum wait,
- channel (voice/chat),
- business rules and overrides,
- time of day, holidays, office hours,
- fallback policy.

### 7.2 Routing modes

| Mode | Description | Use case |
|---|---|---|
| Direct extension | Route to a specific operator extension. | Dedicated customer/operator relationship, VIP, appointment. |
| Queue | Route to a 3CX queue; 3CX distributes to agents. | Pooled inbound, skills/team routing, overflow. |
| Ordered candidates | Try extension A, then B, then queue C. | Agenda/priority with resilience. |
| Fallback queue | Local 3CX queue if BFF is unavailable or no candidate is available. | Reliability. |
| Voicemail | Route to voicemail/announcement. | After hours, full queue, no agents. |
| Callback | 3CX native callback or BFF-managed callback. | Customer does not want to wait. |
| Reject | Play an announcement and end the call. | Compliance, blocked caller, capacity. |

### 7.3 Decision response

The BFF returns an ordered list of targets. The script attempts them in order. Example:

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
- The BFF must answer within a defined deadline, for example 500 ms to 1 second.
- If the BFF is slow, the script may continue MOH and poll a little longer, but must have a hard deadline.
- If the BFF is unavailable, the script routes to a **local fallback queue/voicemail** configured in 3CX. The fallback must not depend on AWS.
- If a target fails (busy, no answer, unreachable), the script reports the failure and tries the next target, or asks the BFF for a revised decision.
- If all targets fail, the script uses the fallback.
- The BFF must be idempotent and handle duplicate callbacks/retries.

### 7.5 Example decision table

| Condition | Decision |
|---|---|
| Customer matched to case, owner 205 on shift and available | Try 205 for 15 s. |
| 205 busy on outbound call | Try next eligible operator 201 for 15 s. |
| 205 and 201 unavailable | Route to queue 800 with priority. |
| VIP customer, owner 205 on shift | Try 205 first; do not overflow before 30 s. |
| Outside office hours | Play closed announcement, offer callback or voicemail. |
| BFF timeout/unreachable | Local fallback queue 800. |
| Caller blocked/compliance rule | Play announcement and end call. |

### 7.6 Why not queue pickup

The original idea — put all calls in a queue and pick them from the frontend — is not supported by the 3CX Call Control API:

- queue calls are owned by the queue engine,
- there is no documented pickup API,
- `answer`/`divert`/`routeto` on queue participants commonly fail with `403`,
- the Web Client pickup button is not exposed as an API.

Therefore, the BFF should select the **destination** (extension or queue) before the call is routed. Once the call is in a queue, 3CX owns distribution.

---

## 8. Operator presence and agenda

### 8.1 Agenda as the source of truth

The BFF owns the agenda:

- shifts and working hours,
- breaks and appointments,
- assigned cases and customers,
- planned outbound calls,
- availability exceptions.

3CX should not be the source of truth for the agenda. 3CX should receive the resulting presence/queue state and execute routing.

### 8.2 Mapping agenda to 3CX

The BFF can influence 3CX in several ways, subject to validation:

1. **Queue login/logout** via XAPI:
   - V20 U4+ supports `PATCH /xapi/v1/Users({id})` with `QueueStatus: "LoggedIn"` or `"LoggedOut"`.
   - This appears to be a global queue status, not per-queue.
   - Per-queue login/logout is not clearly exposed in the public API; a commercial add-on may be required.
2. **Agent status** (Available/Away/DND) via XAPI or supported dial codes, if available.
3. **Queue membership** via XAPI, if the design uses static team queues.
4. **Direct extension routing**, where 3CX queue status is less relevant and the extension’s busy state is the main signal.

### 8.3 Busy and refusal

- If the operator is on an active inbound/outbound call, the BFF should not route to them.
- 3CX queue settings can also prevent targeting agents on a call, depending on configuration.
- If the operator declines or does not answer:
  - the script’s `RouteToAsync` attempt fails or times out,
  - the BFF chooses the next candidate or fallback.
- A true “accept/decline before ringing” UI would require the frontend to control the operator’s device or act as a softphone. That is not part of the current scope and may not be supported by the Call Control API for normal extensions.
- The recommended first-phase UX is: the operator’s 3CX app/phone rings, and the frontend shows the same call with case context. The operator answers or declines on the 3CX client.

### 8.4 Wrap-up and availability

- After a call, the operator may need wrap-up time before receiving another call.
- The BFF can model wrap-up and avoid routing to the operator during that period.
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
| Routing decisions | BFF | Real time |
| Historical calls | 3CX CDR/reporting (validate access) | Near real time/batch |
| Recordings | 3CX recording storage/export (validate) | After call |
| Transcripts | BFF STT pipeline or 3CX native transcription (validate) | After call |
| Chat messages | 3CX Chat API or Meta/Twilio | Real time |
| Dispositions | Operator frontend | At wrap-up |

### 9.3 Correlation

The BFF must assign an `interactionId` at call start and propagate it through:

- the Call Script,
- the BFF routing decision,
- the telephony connector,
- the case timeline,
- the recording/transcript pipeline.

3CX IDs (`callid`, participant ID, queue, extension, recording ID) must be stored on the interaction. A fallback correlation strategy is needed for calls that are not BFF-routed:

- caller number + time window,
- extension + time window,
- CDR unique ID,
- recording file metadata.

### 9.4 Critical question for 3CX

How does the BFF obtain **complete historical call data** for all calls, including calls that never reached the BFF (direct calls, missed calls, queue-only calls, callbacks)?

Possible mechanisms:

- 3CX CDR output to a database or file,
- XAPI reporting endpoints,
- scheduled report exports,
- a 3CX partner/middleware integration.

This must be validated before committing to the case timeline design.

---

## 10. Transcription

### 10.1 Recommended approach

**Phase 1: post-call transcription.**

1. 3CX records the call.
2. BFF obtains the recording through a supported 3CX mechanism.
3. BFF sends the recording to an STT service (AWS Transcribe, Whisper, Google Speech, etc.).
4. BFF stores transcript segments with timestamps and speaker labels.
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
- The BFF integrates via the 3CX Chat API/events (validate availability and licensing).
- Pros: unified agent experience, 3CX routing.
- Cons: API limitations, licensing, dependency on 3CX chat features.

**Option B: Direct Meta/Twilio integration in the BFF**

- BFF connects directly to WhatsApp Cloud API / Facebook Messenger / Twilio.
- BFF owns conversation state, templates, and compliance.
- 3CX handles voice only.
- Pros: full control, consistent with BFF-owned case timeline.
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
| 1 | Operator browser | AWS BFF | HTTPS/WSS 443 | Public TLS, WAF, auth, CORS, ALB WebSocket support |
| 2 | AWS BFF | On-prem 3CX | HTTPS/WSS 443 | PBX reachable from AWS, trusted cert, OAuth |
| 3 | On-prem 3CX Call Script | AWS BFF | HTTPS 443 | PBX egress allowed, DNS, TLS trust, proxy support |
| 4 | AWS BFF | STT/chat providers | HTTPS 443 | Egress, credentials, retries |
| 5 | AWS BFF | Case DB/S3/OpenSearch | AWS internal | VPC/SG/IAM |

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

- ALB with TLS (ACM) for HTTPS/WSS.
- ECS/Fargate or EC2 for the API/WebSocket tier.
- A **single active telephony connector** for 3CX sockets and tokens.
- RDS/Aurora PostgreSQL for case data.
- S3 for recordings and transcripts.
- Redis/ElastiCache for presence, pub/sub, and pending decisions.
- SQS for asynchronous events/transcription jobs.
- OpenSearch for transcript/message search.
- Secrets Manager/SSM for credentials.
- CloudWatch, X-Ray, alarms.
- WAF and rate limiting.
- VPC private subnets, NAT gateway for egress.

The telephony connector is deliberately separated because 3CX invalidates older tokens when a new one is issued for the same client. Multiple BFF instances must not each open their own 3CX sockets. The connector can be active/passive with leader election if high availability is required.

### 12.5 Reliability requirements

- The inbound call flow must not depend on AWS for basic audio. The Call Script plays prompt/MOH locally.
- If AWS is unreachable, the script routes to a local fallback queue/voicemail.
- If the BFF is slow, the script uses a hard deadline and fallback.
- If a target fails, the script tries the next target.
- All interactions are logged with correlation IDs.

---

## 13. Non-functional requirements

### 13.1 Availability

- Inbound call routing: target 99.9% availability, excluding carrier/PBX outages.
- BFF routing decision: p95 < 500 ms; hard deadline < 2 s.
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
- Authentication and authorization for operators/supervisors/admins.
- WAF, rate limiting, IP allowlists where possible.
- HMAC/shared secret for Call Script ↔ BFF.
- Secrets management.
- Least-privilege IAM.
- Audit logs.
- No unauthenticated public WebSocket.

### 13.5 Compliance

- Recording consent and announcement.
- GDPR/data protection.
- Retention and deletion.
- PII redaction in transcripts where required.
- Access control and audit.
- WhatsApp/Facebook platform policies.

### 13.6 Observability

- Structured logs with correlation IDs.
- Metrics: calls, routing decisions, failures, latency, queue depth, callback success, transcript jobs.
- Alarms: BFF unavailable, 3CX disconnected, high routing latency, transcription failures.
- Dashboards for operations and supervisors.

### 13.7 Maintainability

- Versioned routing rules.
- Explainable decisions.
- Test coverage for routing policy.
- Configuration changes audited.
- Feature flags for new channels/routing modes.

---

## 14. Risks and mitigations

| Risk | Impact | Mitigation |
|---|---|---|
| BFF/AWS unavailable | Incoming calls stuck or dropped | Local prompt/MOH + local fallback queue/voicemail in the Call Script |
| PBX not reachable from AWS | Call Control/outbound calls fail | Public PBX FQDN, VPN/tunnel, or on-prem connector |
| PBX cannot reach AWS | Call Script callback fails | Egress allowlist, proxy support, on-prem connector |
| 3CX token invalidation | Multiple BFF instances break calls | Single active telephony connector; leader election |
| Queue/agent status API limits | Agenda cannot drive 3CX routing | Use direct extension routing, global QueueStatus, or validate per-queue API |
| No complete CDR access | Case timeline missing calls | Validate XAPI/CDR/export; add middleware if needed |
| No transcript API/recording access | Transcription blocked | Post-call recording export + external STT; validate 3CX recording access |
| Live transcription unsupported | Agent assist delayed | Defer to later phase; use 3CX native transcription if available |
| Chat API limits | WhatsApp/Facebook integration incomplete | Choose 3CX-native vs direct Meta/Twilio early |
| Operator accept/decline UX | Frontend cannot control the phone | Use 3CX client ring + frontend notification; document limitation |
| Per-operator queues | Poor distribution/efficiency | Prefer team/skill queues, priorities, overflow |
| Routing rules undefined | Rework and delays | Discovery phase; decision table; sign-off |
| Security exposure on AWS | Unauthorized calls/data access | Auth, WAF, HMAC, least privilege, audits |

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

1. Routing policy: which conditions are native 3CX (queue/skill/priority) and which are BFF-only?
2. Queue model: team/skill queues vs per-operator queues.
3. Operator acceptance model: answer on 3CX client vs in-app accept/decline.
4. Callback policy: native 3CX callback vs BFF-managed callback.
5. Transcription: post-call only vs live; provider; retention; consent.
6. WhatsApp/Facebook: 3CX-native vs direct Meta/Twilio.
7. AWS deployment: public PBX access vs VPN/tunnel vs on-prem connector.
8. Data retention and privacy policy.
9. Reporting/SLA definitions.
10. Phase 1 scope and acceptance criteria.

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
  - HTTP call to BFF,
  - `RouteToAsync` to extension/queue,
  - fallback behavior.
- Validate 3CX APIs:
  - Call Control events,
  - XAPI queue status,
  - CDR/reporting access,
  - recording access,
  - Chat API.
- Confirm licensing and support boundaries.
- Finalize routing requirements and decision table.

### Phase 1 — Core inbound routing and case timeline (4–6 weeks)

- Call Script + BFF routing decision API.
- Prompt/MOH and local fallback.
- Direct extension and queue routing.
- Operator presence/agenda integration.
- Case timeline with live calls and basic history.
- Operator notification and case context.
- Audit and observability.

### Phase 2 — Outbound, callbacks, supervisor (4–6 weeks)

- Outbound click-to-call and preview calling.
- Busy/refusal handling.
- Native queue callbacks and reporting.
- Supervisor view.
- Historical CDR ingestion and complete case timeline.
- Dispositions and reporting.

### Phase 3 — Transcription and QA (4–6 weeks)

- Post-call recording ingestion.
- STT pipeline and transcript storage/search.
- Transcript UI in the case timeline.
- Consent/retention controls.
- QA/search features.

### Phase 4 — WhatsApp/Facebook (4–6 weeks)

- Channel decision and integration.
- Case timeline chat threads.
- Templates, attachments, compliance.
- Routing/assignment for chats.
- Supervisor visibility.

### Phase 5 — Advanced (later)

- Live transcription/agent assist.
- Predictive/progressive dialing.
- Advanced WFM and forecasting.
- Skills-based routing enhancements.
- Analytics and AI summaries.
- Multi-tenant/HA expansion.

---

## 17. Acceptance criteria

### 17.1 Inbound routing

- Caller hears announcement/MOH within the target time.
- BFF decision is returned within target or fallback is applied.
- Direct extension and queue routing work.
- No-answer/busy/refusal moves to the next candidate or fallback.
- Caller hangup and call end are recorded correctly.
- No call is stuck when AWS/BFF is unavailable.

### 17.2 Operator workspace

- Operator sees agenda and current case.
- Incoming call notification shows customer/case context.
- Operator can see previous calls and durations for the case.
- Operator can open recordings/transcripts.
- Operator can start an outbound call from the case.
- Operator can set availability/status.

### 17.3 History and transcription

- Calls not routed by the BFF appear in the case timeline (missed/direct/queue).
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
- Runbooks for BFF/AWS/3CX outages.

---

## 18. Appendices

### A. Call Script ↔ BFF API contract (proposal)

**Authentication**

- TLS required.
- Shared secret + HMAC-SHA256 signature.
- Headers:
  - `X-Callflow-Key: <key-id>`
  - `X-Callflow-Timestamp: <unix-ms>`
  - `X-Callflow-Signature: hex(hmac_sha256(secret, timestamp + "." + body))`
- Reject timestamps outside a small window (for example ±5 minutes).
- Optional IP allowlist.

**Register call**

```http
POST /v1/callflow/calls
Content-Type: application/json
```

```json
{
  "callflowCallId": "cf_01J...",
  "startedAt": "2026-11-11T09:14:00.000Z",
  "direction": "inbound",
  "caller": { "number": "+39346...", "name": "Mario Rossi" },
  "did": "390244401621",
  "trunk": "IT-TRUNK-1"
}
```

Response:

```json
{
  "interactionId": "int_01J...",
  "pollAfterMs": 100
}
```

**Get decision**

```http
GET /v1/callflow/calls/{interactionId}/decision
```

- `204 No Content` — still computing.
- `200 OK` — decision.

```json
{
  "decisionId": "dec_01J...",
  "action": "route",
  "announcement": "wait-prompt-1",
  "targets": [
    { "type": "extension", "value": "205", "timeoutSec": 15 },
    { "type": "queue", "value": "800", "timeoutSec": 120 }
  ],
  "fallback": { "type": "queue", "value": "800" },
  "reasonCode": "CASE_OWNER_AVAILABLE",
  "ttlSec": 60
}
```

**Report event**

```http
POST /v1/callflow/calls/{interactionId}/events
```

```json
{
  "event": "route_failed",
  "target": { "type": "extension", "value": "205" },
  "reason": "no_answer",
  "at": "2026-11-11T09:14:15.000Z"
}
```

Allowed events: `route_attempt`, `route_succeeded`, `route_failed`, `fallback_used`, `caller_hangup`, `call_ended`, `error`.

**End call**

```http
POST /v1/callflow/calls/{interactionId}/end
```

```json
{
  "reason": "routed" | "caller_hangup" | "timeout" | "error",
  "endedAt": "2026-11-11T09:16:31.000Z"
}
```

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

- **BFF** — Backend for Frontend; the application layer between the operator UI and 3CX.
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
| Version | 0.1 |
| Status | Draft for discussion |
| Owner | Engineering |
| Next review | After 3CX validation workshop |
| Changes | Initial requirements/architecture draft |
