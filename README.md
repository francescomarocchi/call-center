# 1. What the application is

**MyCarSafe Call Center** is an operator workspace for an insurance claims call center.

Operators use it to:

- work a queue of insurance cases;
- identify incoming callers and match them to a case;
- open/lock a case while working it;
- call the customer from the browser;
- record call outcome and case feedback;
- schedule callbacks and receive reminders;
- see incoming calls and queue-waiting calls;
- pause/resume their availability;
- review call history and CDR-reconciled outcomes.

The backend is a standalone **.NET 10** service. The frontend is **React + Vite + Zustand**. Data lives in **MySQL**. Telephony is **3CX**.

---

# 2. High-level architecture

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

The API is the only component that talks to 3CX. The browser never sees 3CX credentials.

---

# 3. Frontend

Location: `src/app/`, `src/features/`, `src/shared/` (feature-oriented frontend; see `AGENTS.md`).

Main screens:

| Area | Purpose |
|---|---|
| **Coda di lavoro** | Cases by queue, filters, search, next-case locking |
| **Case detail** | Context, structured residence address with geocoding, eligible carbodyshops map/list with driving distance, appointment slot selection, claim, vehicle, recent calls, diary, call/wrap-up actions |
| **Chiamate** | Call ledger with direction, status, disposition, duration |
| **Configurazione** | Runtime settings: call window, global max attempts, wrap-up, max carbodyshop driving distance, reminders, refresh timings, company phones, carbodyshop CRUD and appointment slots |
| **Agenda ricontatti** | Callback agenda and reminders |
| **Prompt case selector** | When an incoming caller has multiple matching cases |

Key UI behaviours:

- **Incoming call hero**: large blue banner with caller, case, status and “Rispondi al telefono”.
- **Outbound call banner**: compact, with live state.
- **Orange call-waiting notice**: when a caller arrives while the operator is busy; dismissable.
- **Wrap-up dialog**: per-call summary, outcome, callback, appointment, claim number.
- **Pause button**: top bar, available also during a call.
- **i18n**: Italian default, English toggle, persisted.
- **Dark/light theme**.
- **Realtime reconnect**: pending calls/prompts are replayed by the backend on `hello`.

---

# 4. Backend

Location: `backend/src/CallCenter.Core/`

The backend uses **vertical slices**:

```text
Features/<Feature>/
  <Endpoint>.cs
  Domain/
  Infrastructure/
```

Main areas:

| Feature | Responsibility |
|---|---|
| `Auth` | Dev/Cognito auth, operator activation, company/extension, pause/resume |
| `Cases` | Queue, lock, next case, detail, notes, callbacks, wrap-up, claim number |
| `Calls` | Outbound start, hangup, ledger, live trackers, CDR ingestion |
| `Prompts` | PBX `/api/prompts`, operator prompts, case selector |
| `Telephony` | 3CX OAuth, Call Control WS, XAPI, routing resolver, queue status, realtime |
| `Settings` | Runtime `app_settings` and settings API |
| `Carbodyshops` | Carbodyshop CRUD/slots, insurance links, server-side geocoding/driving routing, case address update, eligible workshop search, appointment staging and transactional booking |
| `Shared` | EF Core, persistence, seed, realtime connections, limits/defaults |

Important services:

- `ThreeCxConnector`: persistent Call Control WebSocket, reconnect, event queue.
- `IncomingCallRouter`: app-DN routing, queue-delivered call detection, live banner.
- `InboundCallTracker`: tracks inbound calls through the shared `ActiveCallsMonitor` snapshot.
- `OutboundCallService`: click-to-call, device-specific `makecall`, outbound tracking.
- `CdrIngestionService`: periodic CDR reconciliation.
- `RoutingResolver`: caller → case → owner/pool → extension.
- `PromptManager`: operator prompts/case selector.
- `QueueStatusService`: pause/resume 3CX queue login.
- `OperatorWorkState`: store-backed after-call wrap-up lock.

---

# 5. Data model

Main tables:

| Table | Meaning |
|---|---|
| `insurances` | AXA / GENERALI / UNIPOL |
| `operators` | Operator profile, insurance, pause flag |
| `operator_extensions` | Current and historical extension per operator |
| `cases` | Customer, structured residence address + geocoding metadata, vehicle, claim, status, assignment, outcome, attempt counter, staged/confirmed carbodyshop and appointment snapshot |
| `carbodyshops` | Name, contacts, structured address + lat/lng/geocoding metadata, active flag, notes, `slots` JSON (opening hours + appointment slots) |
| `carbodyshop_insurances` | Many-to-many link between carbodyshops and insurance companies |
| `carbodyshop_appointments` | Authoritative appointment reservations created when a channeled case closes; unique case + unique shop/slot interval |
| `case_notes` | Internal/external diary notes |
| `case_callbacks` | Agreed/personal callbacks, active and superseded |
| `call_records` | Local call ledger: direction, status, timings, operator, 3CX ids, disposition |
| `call_segments` | CDR segments used for reconciliation |
| `app_settings` | Runtime settings, including wrap-up time and global max attempts |
| `shared_state` | TTL key/value shared state (`ISharedStateStore`): registries, prompts, presence, wrap-up lock, runtime settings |

`cases` stores only `AttemptCount`. The maximum is a single global value in
`app_settings.default_max_attempts`; changing it applies to all cases, including
existing ones.

### Customer address, carbodyshops and appointments

- Customer address is structured (`street`, `house_number`, `city`, `province`,
  `postal_code`, `country`) with `latitude`/`longitude` and geocoding metadata
  (`geocoding_provider`, `geocoding_accuracy`, `geocoding_status`,
  `geocoding_error`, `geocoded_at_utc`). Legacy `cases.address` free text is kept
  and updated as a formatted compatibility string; the migration also performs a
  best-effort split of existing free-text addresses into street/city.
- The case detail page edits the address inline. Saving geocodes it server-side;
  if a carbodyshop was already staged, its driving distance/duration is
  recomputed and the selection is flagged stale when out of range or invalid.
- Carbodyshops are managed from **Configurazione → Carrozzerie** (open to any
  authenticated operator for now) with contacts, structured address, linked
  insurance companies, active flag, notes and `slots` JSON. Addresses are
  geocoded on create/address change; geocoding failure is saved with metadata and
  shown in the UI.
- `slots` JSON schema (validated server-side):
  ```json
  {
    "openingHours": {
      "monday": { "opensAt": "08:30", "closesAt": "18:00" }
    },
    "slots": [
      {
        "key": "2026-12-18-0900",
        "startUtc": "2026-12-18T09:00:00Z",
        "endUtc": "2026-12-18T10:00:00Z"
      }
    ]
  }
  ```
  Slot keys must be unique, `endUtc` after `startUtc`, slots must not overlap and
  opening hours use `HH:mm`. Past and reserved slots are reported unavailable.
- Eligible carbodyshops are filtered by the case insurance via
  `carbodyshop_insurances`, active status, and the configured maximum **driving**
  distance (`app_settings.workshop_max_distance_km`, default 20, editable in
  Settings). Driving distance and duration come from a routing provider, never
  straight-line distance.
- Case detail shows a Leaflet map using OpenStreetMap tiles only when at least
  one eligible carbodyshop is in range, fitted to the customer and in-range
  shops, alongside a table sorted nearest to farthest. If none are in range, the
  map is hidden and a localized IT/EN message is shown.
- Selecting a shop opens a modal with its available slots; confirming stages the
  shop + slot on the case without reserving it. Wrap-up (end of call) submits the
  closed case and performs the authoritative exclusivity check in a MySQL
  transaction: `SELECT ... FOR UPDATE` on the carbodyshop row, a locking overlap
  query on `carbodyshop_appointments`, then insert protected by unique indexes on
  `case_id` and `(carbodyshop_id, slot_start_utc, slot_end_utc)`. The losing
  concurrent operator gets HTTP 409 (`code: slot_overlap`) and the case stays
  open so they can pick another slot. Closed cases reject all further edits.
- Map/provider configuration (environment variables, mapped in compose):
  ```text
  GEOCODING_PROVIDER=Nominatim          # Nominatim or Disabled
  GEOCODING_BASE_URL=https://nominatim.openstreetmap.org
  GEOCODING_USER_AGENT=MyCarSafeCallCenter/1.0
  GEOCODING_EMAIL=
  GEOCODING_ACCEPT_LANGUAGE=it
  GEOCODING_TIMEOUT_SECONDS=10

  ROUTING_PROVIDER=Osrm                 # Osrm, OpenRouteService, Demo or Disabled
  ROUTING_BASE_URL=https://router.project-osrm.org
  ROUTING_API_KEY=                      # required for OpenRouteService
  ROUTING_PROFILE=driving               # ORS: driving-car
  ROUTING_TIMEOUT_SECONDS=10
  # Demo = opt-in deterministic offline demo routing (road factor 1.3,
  # average urban speed 35 km/h). Use only for local demos, never production.

  WORKSHOP_MAX_DISTANCE_KM=20           # initial seed value; editable at runtime
  ```
  Public Nominatim usage policy requires a meaningful User-Agent and at most one
  request per second (the provider throttles serialized requests); public OSRM is
  a demo service with no SLA. Use private/self-hosted instances or an
  OpenRouteService key for production load. Geocoding/routing failures are
  handled gracefully: address saves keep metadata with a failed status, routing
  failures exclude unrouteable shops and surface a warning instead of falling
  back to straight-line distances.
- Seed data creates three demo carbodyshops with future slots and insurance
  links (Torino for AXA/GENERALI/UNIPOL, Milano for AXA/GENERALI, Bologna for
  AXA/UNIPOL) and demo case addresses with deterministic coordinates so the map
  works even if external geocoding is unavailable; routing still needs a working
  routing provider (or set `ROUTING_PROVIDER=Disabled` to see graceful warnings).

---

# 6. 3CX integration

The committed, stable version uses a **shared XAPI `ActiveCalls` snapshot** for live call state and **Call Control events** for queue-delivered call detection and immediate refreshes.

| Surface | Use |
|---|---|
| OAuth `/connect/token` | Client-credentials token, cached |
| Call Control WebSocket `/callcontrol/ws` | Participant events, request/response, queue call detection |
| Call Control `routeto` | Optional auto-route when `PBX_AUTOROUTE=true` |
| Call Control participants | Fallback state, hangup/drop |
| Call Control `GET /callcontrol/{dn}/devices` | Outbound device discovery |
| Call Control device `makecall` | Primary click-to-call path |
| XAPI `GET /xapi/v1/ActiveCalls` | Shared 1 s snapshot (`ActiveCallsMonitor`) while a call is tracked; no requests when idle |
| XAPI `Pbx.DropCall` | Hangup |
| XAPI `ReportCallLogData` | CDR history reconciliation |
| XAPI `PATCH /Users({id})` `QueueStatus` | Pause/resume queue availability |
| CFD `SimpleRoute.cs` | RoutePoint: answer, MOH, call `/api/prompts`, route, fallback 805 |

`SimpleRoute.cs` is deployed on the PBX, not compiled by the API.

---

# 7. The call flows

## Inbound DID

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
- The backend returns the extension immediately; it does not wait for a consent click anymore.
- If several cases match, the call is still routed and the operator gets a case selector.
- If the owner is busy, the call goes to another operator or 805, and the busy owner gets the orange `call-waiting` notice.

## Queue delivery (805)

- Queue calls bypass `/api/prompts`.
- The API client monitors operator extensions (`201`, `202`, …).
- Call Control participant events produce the live blue banner with `reason: QUEUE_CALL`.
- `InboundCallTracker` follows the call through the shared XAPI `ActiveCalls` snapshot until it ends.
- Wrap-up opens only when XAPI says the call is gone.

## Outbound

```text
Case detail → POST /api/calls/outbound
  → device-specific HTTP makecall
  → operator phone rings
  → operator answers
  → 3CX dials the customer
  → WS outbound-call / call-state / call-ended
  → wrap-up
```

The device-specific endpoint was essential: the legacy DN `makecall` produced “call transfer failed”.

Registered devices are tried sequentially in priority order: desktop/Windows first,
then remaining devices such as the Mobile Client. If `makecall` is rejected, or if no
call leg appears in `ActiveCalls` within the short per-device fallback grace
(`PBX_OUTBOUND_DEVICE_FALLBACK_MS`, default 3000 ms), the next device is tried. Once
a real Ringing/Active leg is seen, no further devices are tried. Set
`PBX_OUTBOUND_DEVICE` to a device id/user-agent substring (for example `Mobile`) to
prioritize it.

## Pause

```text
PUT /api/me/pause
  → operators.is_paused = true
  → RoutingResolver skips the operator
  → 3CX PATCH Users({id}) QueueStatus = LoggedOut
```

Resume does the inverse. The current implementation controls the **global** 3CX queue status; if the operator is the only agent, queue 805 becomes empty and 3CX exits the queue instead of holding callers. That is native 3CX behavior; a dummy agent or holding CFD is still needed for that case.

## Wrap-up

- Call ends → backend sends `call-ended`.
- UI opens the wrap-up dialog.
- Operator saves summary/outcome/callback/claim.
- Backend starts a wrap-up lock (`WRAP_UP_SECONDS`, default 120) so new backend-routed calls do not interrupt.
- Submitting wrap-up clears the lock.
- 3CX queue Wrap-Up Time should be aligned to the same value for queue calls.

## CDR

- `CdrIngestionService` runs every 2 minutes.
- It reads `ReportCallLogData` with an overlapping window.
- It groups CDR segments by `MainCallHistoryId`/`CallHistoryId`.
- It matches the local `call_records` row by 3CX history id, call id, or phone/time fallback.
- It writes disposition, queue/ring/talk times, termination reason and detailed `call_segments`.
- It only enriches records the BFF already created; it never invents records for arbitrary PBX traffic. Unrouted prompt attempts are recorded by `PostPrompt`, and ambiguous phone matches stay unlinked.

---

# 8. Auth and configuration

- `AUTH_MODE=Dev`: trusts `X-Dev-User` header, default `dev-operator`.
- `AUTH_MODE=Cognito`: validates Cognito access tokens from the existing Auth API.
- Runtime settings live in `app_settings` and are edited from **Configurazione**.
- `default_max_attempts` is global: `cases` stores only `AttemptCount`, and the limit applies to existing cases too.
- Deployment settings (PBX host, client credentials, DID, app DN) stay in environment variables.

Key environment groups:

```text
PBX_*           3CX host, OAuth, app DN, DID, fallback, timeouts
PROMPT_*        /api/prompts token, timeouts, options, fallback queue
WRAP_UP_SECONDS after-call work window
CDR_INGESTION_* post-call ingest
GEOCODING_*     Nominatim/OSM geocoding provider (base URL, user agent, timeout)
ROUTING_*       OSRM / OpenRouteService driving distance + duration provider
WORKSHOP_MAX_DISTANCE_KM initial max driving distance (runtime setting afterwards)
AUTH_* / COGNITO_* authentication
MYSQL_*         database
SEED_ENABLED    demo data
```

---

# 9. Realtime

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

On reconnect, the backend re-sends pending incoming calls, waiting notices, prompts and current outbound call.

---

# 10. What was built over these days

In practical order:

1. Connected the existing operator workspace to the .NET API and 3CX.
2. Implemented the PBX Call Flow Script contract and `/api/prompts`.
3. Added case/operator/extension resolution and fallback to queue 805.
4. Added inbound call records, live tracking and realtime call events.
5. Built the large incoming-call hero and compact outbound banner.
6. Added case matching, case selector, caller lookup and call-to-case linking.
7. Added wrap-up: per-call summary, case outcome, callbacks, appointments, claim number.
8. Added callback agenda and reminders.
9. Added runtime settings and i18n.
10. Added operator pause and 3CX queue status integration.
11. Added the orange “called while you were busy” notice and queue-delivered live calls.
12. Fixed outbound click-to-call by moving to the device-specific `makecall` endpoint and selecting the right device.
13. Added wrap-up lock so feedback time is protected.
14. Tried an event-only live-state design, hit 3CX leg/event ordering problems, and **reverted it** to the stable XAPI polling version you have now.
15. Added a shared `ActiveCallsMonitor`: one XAPI request per second while any inbound/outbound call is tracked (none when idle), refreshed immediately by Call Control participant events.

---

# 11. 3CX limits and what to watch

The current stable version polls XAPI for live state through a single shared monitor. That is reliable, and the request count no longer grows with concurrency:

| Operation | Current cadence | Risk |
|---|---|---|
| `ActiveCalls` (all inbound + outbound trackers) | **1 request/sec while a call is tracked; 0 when idle**, plus an immediate refresh on Call Control events | Constant; independent of concurrent calls |
| CDR report | Every **2 min**, up to **40 × 500** rows | Heavy reporting load |
| Device list + makecall | Per outbound call | Low |
| Queue status patch | Pause/resume only | Low |
| Call Control WS | Persistent | Low, but single connection |

Practical limits:

- **Only one API process may use the same `PBX_CLIENT_ID`.** 3CX invalidates the old token.
- `ActiveCalls` returns the full list. `ActiveCallsMonitor` polls it once per second only while at least one call is tracked and stops when the last tracker ends; every tracker reads the same snapshot, so concurrency no longer multiplies the request count. A Call Control participant event wakes the monitor immediately, so ringing/answered stays sub-second.
- The initial CDR backfill (24h) is the heaviest CDR job. For the demo, you can increase `CDR_INGESTION_INTERVAL_SECONDS` or reduce `CDR_INGESTION_INITIAL_LOOKBACK_MINUTES`.
- Pause uses global `QueueStatus`; pausing the only queue agent empties 805 and 3CX stops holding callers. A dummy agent or holding CFD is needed for “pause and keep queued”.
- The frontend cannot pick a waiting queue call; queue distribution belongs to 3CX.
- `PBX_AUTOROUTE` must have a single owner: either the C# listener or the PBX script, not both.

For the demo in two days, the safest operating profile is:

```text
- one API instance
- PBX_AUTOROUTE=false
- low concurrent call count
- keep the shared 1 s ActiveCalls polling (it stops when idle)
- keep CDR interval at 120s or raise it
- align 3CX queue wrap-up with WRAP_UP_SECONDS
```

The **shared ActiveCalls cache** is implemented: `ActiveCallsMonitor` makes one XAPI request per second while at least one call is tracked (none when idle), every tracker reads the same snapshot, and Call Control participant events trigger an immediate refresh. That keeps the proven polling model without the linear request growth. Passive TCP CDR is the next step for the reporting load.

---

# 12. Demo checklist

1. `docker compose up -d --build`
2. Hard-refresh the browser.
3. Confirm `/api/telephony/status` shows `connected: true`.
4. Confirm the 3CX API client monitors `201` and other operator extensions.
5. Test inbound DID → case match → blue hero → answer → wrap-up.
6. Test outbound click-to-call → phone rings → answer → customer dialed → wrap-up.
7. Test pause/resume and note the queue no-agent behavior.
8. Test a second call while busy → orange notice.
9. Call volume no longer multiplies `ActiveCalls` requests; watch the CDR interval and the 3CX host resources instead.
10. Open an AXA case with a Torino address → verify the map/list of eligible carbodyshops, open a shop card/marker, choose a slot, then wrap up as Channeled; the case closes and the slot becomes occupied for another case.
11. Edit a case address inline and verify geocoding + stale selection warning; in Configurazione → Carrozzerie add/edit a workshop with `slots` JSON and check the max distance setting.

