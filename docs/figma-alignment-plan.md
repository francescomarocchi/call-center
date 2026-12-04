# Figma operator flow → PoC plan

**Branch:** `feat/figma-alignment`
**Reference extract:** [`figma-operator-flow.md`](./figma-operator-flow.md) (source: Figma `Q6BRESqKeMmAYf1HqFdpJs`)

The wireframe is a **reference, not the approved specification**. It is a low-fidelity
pilot with fictional data. Where the file says *proposta digit* or *Da confermare* we pick
a documented default and keep it easy to change.

## Principles

1. Keep `CaseStatus` (New/Assigned/InProgress/Closed) for assignment and telephony.
2. Add the wireframe's business **Stato** alongside it:
   `Nuovo contatto`, `Da richiamare`, `Canalizzato`, `Non canalizzato`, `Non canalizzabile`.
3. Separate **Riepilogo chiamata** (per call) from **Esito pratica** (once per case).
4. Claim lifecycle: `Non aperto` → `Aperto` with claim number.
5. One operator holds a case while working it; others read only.
6. Simulate external effects (SMS, email, MyCarSafe job creation); never fake a success
   message without saying it is simulated.

## Activities

### Step 0 — Spec baseline — **done**
- [x] Extract all screens, copy, rules and open questions into `docs/figma-operator-flow.md`.
- [x] Record vocabulary, state machine and implementation mapping.
- [x] No application code changed.

### Step 1 — Data model foundation — **done**
- Case: `State`, `ClaimState`, `ClaimNumber`, `ClaimLevel`, `ClaimType`, `Plate`,
  `AttemptCount`, `CallbackAtUtc`, `CallbackKind`, `DueAtUtc`,
  `WorkshopName`, `WorkshopDistanceKm`, `LockedByOperatorId`, `LockedAtUtc`,
  `Outcome`, `OutcomeSubstate`, `AppointmentAtUtc`.
- Call: `Summary`, `SummaryNote`.
- EF migration, DTO/projection, richer seed data matching the wireframe.
- **Acceptance:** API exposes the new fields; existing tests pass.
- Implemented: enums + fields, `AddOperatorFlowFields` migration with backfilled defaults,
  `CaseDto`/`CallRecordDto`, wireframe-style AXA seed (Bianchi, Rossi, Verdi, Gallo, Conti,
  Riva, Testa, Neri) and a second seed operator for the lock demo.

### Step 2 — Queue A1 — **done**
- Filters: `Tutte`, `Sinistro non aperto`, `Sinistro aperto`, `Da richiamare`, `In attesa sinistro`.
- Ordering: callbacks due first, then priority, then due date.
- `POST /api/cases/next` for **Prossimo incarico**; search by name, claim, company, plate.
- Queue columns, callback banners (◆ concordato / ◇ mio), attempt counter, working operator.
- **Acceptance:** filters/order correct; next opens and locks the top case.
- Implemented: five wireframe filters + `Chiuse` archive, priority rank fix (string
  enums sorted alphabetically before), callback-due-first ordering, search by
  claim/plate/company, `GET /cases/callbacks`, `POST /cases/next`, `POST /cases/{id}/open`,
  queue UI with banners, attempt counter, distance, due date and lock chip.

### Step 3 — Preview A2 + lock — **done**
- Three columns: **Contesto pratica**, call action + summary + recent activity, **Leve e diario**.
- Lock on open, read-only when held by someone else, release on exit/outcome.
- Diary notes: internal (call center only) vs external.
- **Acceptance:** second operator cannot work a locked case; call history and notes still work.
- Implemented: three-column preview (context / action+summary+recent / levers+diary),
  `POST /cases/{id}/open` + `release`, read-only banner with holder and time, disabled
  call/note actions when read-only, internal/external notes (`CaseNote.Visibility`),
  claim badge + level, compact call history, due/workshop summary, case address.

### Step 4 — Wrap-up A6 / 2 / 3 — **done**
- Per-call summary and per-case outcome, conditional fields:
  callback date/time/note, non-canalizzato substate, appointment, claim number.
- Persist summary on the call, outcome/state on the case, release lock.
- **Acceptance:** every branch produces the documented state.
- Implemented: `POST /cases/{id}/wrap-up` (summary required; callback date/time, reason,
  substate, appointment, claim number, note); summary attaches to the latest unsummarised
  call or falls back to an internal note; attempt counter and automatic
  `Non canalizzato` after the last attempt; lock released; `WrapUpDialog` with conditional
  fields and simulated automatic actions. 8 new tests cover the branches.

### Step 5 — Post-call and edge screens
- Waiting list (A7), claim number entry (A8), Canalizzato (A9).
- Blocked case (10), empty queue (9), call-not-possible (11), reminder (12).
- Implemented: waiting-claim queue action (“Numero”), `POST /cases/{id}/claim-number`,
  Canalizzato card with simulated MyCarSafe job, definitive-outcome card, queue empty
  state, “Sola lettura” badge, call-window check (UI + API) and attempt/lock/outcome
  guards on outbound calls, global callback reminder within five minutes. 4 new tests.

### Step 6 — Inbound and unknown caller — **done (transfer deferred)**
- Incoming panel, transfer list, plate → surname search, no-match script.
- Reuses existing realtime/3CX integration; no new telephony.

### Step 7 — Close-out — **done**
- State-transition tests, queue-ordering tests, README update, demo seed, final UI pass.
- Implemented: 4 queue-ordering/next tests (136 total), Escape-to-close on both dialogs,
  README operator-flow section, runtime verification against the live stack, and a fix that
  keeps decided cases out of the work queues.

## Post-plan addition — Configurazione

Not part of the wireframe steps, requested after the pilot review:

- `#/settings` page and `GET/PUT /api/settings`.
- Editable at runtime: call window (enabled/start/end/timezone), global max attempts
  (all cases, existing included), callback reminder lead time, company contact phones.
- Stored in the singleton `app_settings` table; the API reads the call window from the DB
  on every outbound attempt.
- Access is open to every authenticated operator for now; the page states that production
  will restrict it to administrators.
- PBX host/client credentials/DID stay in deployment environment variables and are shown
  read-only, because they require a restart.
- 4 tests; total suite at 140.

## Deferred

- Real SMS/email delivery and MyCarSafe job creation (simulated in the UI).
- Campaigns and bulk import (wireframe outbound campaign flow).
- Call transfer (screen 5): the C# connector has no 3CX transfer call.
- Supervisor unlock for stale locks (screen 10 follow-up).
- AI/voice agent for unknown callers (wireframe “fase 2”).

## Status log

| Date | Step | Commit |
| --- | --- | --- |
| 2026-11-25 | Palette + queue tabs + chips | `948a967` |
| 2026-11-25 | Step 0 — spec extract | `552acfc` |
