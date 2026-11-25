# Figma process board → PoC alignment plan

**Branch:** `feat/figma-alignment`
**Status:** proposal (waiting for full-resolution Figma access)

## 1. Access status

The source used so far is the signed `api-cdn.figma.com/resize` image
`2417593269906520965/dbae0050-...`. It exposes at most **1280×1095**, which makes
section/screen titles readable but not the per-screen business-rule bullets
(2–3 px tall). There is no Figma MCP server or API token in this environment.

To extract the rules verbatim we need one of:

- the Figma file URL with view access (preferred), or
- a full-resolution board export (PNG/PDF, ideally 2× or the original frames), or
- a Figma MCP server configured for this session.

What is legible today is enough to align **information architecture, layout,
palette and state semantics**, but not to guarantee the exact field-level rules.

## 2. What the board specifies

Three flows, all in Italian and built on the same insurance-CRM shell:

1. **Flusso operatore** — phases *contatto non aperto* and *contatto aperto*:
   `Code di lavoro` → `Anteprima pratica` → call handling/outcome →
   `Casi particolari` (blocked cases) → `Stati` (state catalogue).
2. **Flusso campagne outbound / inbound** — campaign list, campaign detail,
   contact upload and association, contact lists, campaign-aware calls.
3. **Attività e stati** — incoming call, call in progress, outcome/notes/duration
   capture, and the reference screen listing practice states with colour codes.

Recurring UI conventions:

- three-pane CRM layout: navigation, work area, right-hand contact/case summary;
- dense tables with status chips and a scheduled call window;
- a single navy primary action per screen;
- amber = attention / to verify / scheduled, red = blocked or invalid,
  green = valid / opened, blue = informational;
- annotated warnings and mandatory-field callouts under each screen.

## 3. Alignment principles for this PoC

1. Use the Figma palette (done in `engine.css`, light theme).
2. Make the **work queue** the operator home, not a generic case search.
3. Every call ends with an **operator-entered outcome** and a **next action**
   (callback time, appointment, close, block).
4. Case status must be an explicit **state machine**, not four ad-hoc strings.
5. Keep the existing 3CX/CDR facts (`Disposition`, durations) separate from the
   operator outcome.
6. Italian microcopy and dense, information-first tables.

## 4. Feature inventory vs. current PoC

| # | Feature | Board evidence | Current PoC | Proposed change | Phase |
|---|---|---|---|---|---|
| 1 | Navy light theme, paper background, state colours | whole board | vivid blue theme | tokens + table/header/nav treatment | **done** |
| 2 | Work queue home with tabs (`Da lavorare`, `Da richiamare`, `Appuntamenti`, `Le mie`, `Chiuse`) | `Code di lavoro` | single case table + status filter | queue tabs + counts on the cases page | 1 |
| 3 | Status chips with board semantics | coloured chips in queues | 4 generic badges | chip component: info/warn/ok/danger/muted | 1 |
| 4 | Case preview / three-pane detail | `Anteprima pratica` | detail page, 3 cards + notes | CRM-style layout, right summary rail | 1 |
| 5 | Scheduled callback window in the queue row | yellow slot banner, `Richiama` | none | `NextActionAt` (+ type) on case, shown as slot | 2 |
| 6 | Operator call outcome | outcome screens + annotations | only CDR disposition | `POST /api/calls/{id}/outcome`; outcome enum, note, next action | 2 |
| 7 | Outcome validation | amber/red rule callouts | none | required note/appointment for selected outcomes | 2 |
| 8 | Case state machine | `Stati` screen | New/Assigned/InProgress/Closed | add `ToCallBack`, `Appointment`, `Blocked`; transition rules + audit | 2 |
| 9 | Appointment scheduling | appointment branches | none | appointment date/time + queue visibility | 2 |
| 10 | Blocked / special cases | `Casi particolari`, `Pratica bloccata` | none | block reason, filter, release path | 3 |
| 11 | Case activity timeline | notes + calls + states | notes list + call table | merged timeline (call, note, state, outcome) | 3 |
| 12 | Unknown-caller inbound flow | incoming-call screens | routing alert + live link | "create case from call" action | 3 |
| 13 | Campaign lists / contact upload / association | campaign flow | none | campaigns, CSV import, contact↔campaign | 4 |
| 14 | Callback reminder / overdue highlighting | queue colours | none | derived queue buckets (due, overdue) | 3 |
| 15 | Global lookup by phone | search screens | cases search only | search cases by phone/name/ref across queues | 1 |

## 5. Phased plan

### Phase 1 — information architecture and look (no schema change) — *in progress*

- [x] queue tabs (`Da lavorare`, `In lavorazione`, `Le mie`, `Chiuse`, `Tutte`),
      server-side `queue` filter and priority ordering;
- [x] status chips with board semantics (amber = to work, blue = assigned,
      green = in progress, grey = closed);
- [ ] CRM-style case detail: identity, contact, practice summary rail;
- [x] table header tint, row hover, Italian labels.

### Phase 2 — wrap-up loop (schema change)

Migration: `CaseFile.NextActionAtUtc`, `NextActionType`, `Outcome`,
`OutcomeNote`; optional `AppointmentAtUtc`, `BlockReason`.
Endpoint: `POST /api/calls/{id}/outcome` (operator auth, idempotent),
updating case state + next action; extend `CaseDto` and realtime payload.
UI: end-of-call outcome dialog with conditional validation; queue ordering by
next action.

### Phase 3 — scheduling, special cases, timeline

- due/overdue buckets and `Richiama` shortcut;
- blocked-case flow and reasons;
- activity timeline per case;
- unknown-caller → new case;
- outbound call directly from a queue row.

### Phase 4 — campaigns (needs confirmation)

Campaign entity, contacts, CSV upload, association, campaign-aware queue and
reporting. This is a product-sized feature; confirm whether it belongs in the
PoC.

## 6. Open questions

1. Figma file URL / full-resolution export.
2. Exact state names and allowed transitions (from the `Stati` annotations).
3. Exact outcome codes and which ones require note / appointment / callback.
4. Are campaigns in scope for the PoC or a later phase?
5. Should the operator outcome be mandatory before ending a call, or optional
   with a follow-up reminder?
6. Is the current `CaseStatus` pipeline (New→Assigned→InProgress→Closed) still
   authoritative, or fully replaced by the board's states?
