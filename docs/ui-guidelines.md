# Operator UI guidelines

## Hard rule: operational screens must fit the viewport

The customer does not want to scroll. Treat page scrolling on the case detail
screen as a defect, not as a fallback.

- The app shell uses `100dvh`, with the top bar fixed in the flex layout.
- Normal pages (`#/`, `#/calls`, `#/settings`) may scroll inside `.cc-main`.
- The case detail page uses `.cc-main-case` + `.cc-case-page` and must not
  scroll the page. Primary actions and current-case information stay visible.
- Secondary or long content belongs in a dialog or drawer, opened from a clear,
  fixed action button.
- Use internal scrolling only as a last resort, inside a bounded card or dialog.
  Never let the whole page grow because of a history/list.
- Transient alerts and call banners on the case detail are rendered in the
  `cc-notice-layer` overlay. They must never take height from the cockpit; the
  call waiting banner stays compact while the case page is open. Incoming and
  outbound calls use the right-rail live-call panel instead of top banners.

## Case detail layout

- Three columns: case context, action/status cards, case diary.
- The layout fills the remaining viewport height below the header.
- The call action card contains only the large **Call customer at …** button and
  the **Set status** action. It does not grow.
- **Riepilogo pratica** is the dominant, growing card and sits directly below
  the call action card. It is the surface for workshop search and the most
  important case data.
- The recall card comes next, without a coloured left accent.
- The left context card fills its column and keeps documents pinned at the
  bottom. The last 3 calls are always visible in this card.
- The diary card is capped and shows the latest 3 notes. The full diary and the
  note form live in `CaseDiaryDialog`, opened from the card.
- The activity card is pinned to the bottom of the right column.
- Call history is deliberately **not** rendered inline. It is opened from the
  fixed bottom-left **Call history** button and shown in `CallHistoryDialog`
  with the existing call table and pagination.
- Call wrap-up notes stay on the call record and are shown in the call table's
  "Call summary" column. `case_notes` remains a separate diary concept.
- The callback/recall note is shown in the dedicated recall card on the case.

## Telephony constraints

- The application has **no control over the call**. It cannot mute, hold,
  transfer or hang up. 3CX does not permit that.
- Call state is display-only, driven by 3CX events.
- Do not add call-control buttons to the UI.
- **Set status / Imposta stato** is a business action, not a hang-up control. It
  can schedule a recall, record an outcome, open a claim or close the case. It is
  available whenever the case is editable, regardless of call state.
- The wrap-up dialog still opens automatically when 3CX reports that a call has
  ended; that is a convenience, not a visibility rule for the action.
- Releasing the single-worker lock is part of the back action, not a separate
  button. While a call is live on the case, the UI leaves the case locked and the
  backend rejects release with `409 Conflict`.

## Adding new content to the case page

Ask these questions before adding a section:

1. Is it needed to decide the next action right now? If not, put it behind a
   dialog/drawer.
2. Will it make the center or right column taller than the viewport? If yes,
   summarize it and move the detail to a popup.
3. Can it replace existing content instead of adding another card?
4. Does the page still fit at 1280×720 and 1440×900?

## Responsive fallback

Below 1100 px the three columns collapse into one. Page scrolling is allowed
there because a single-column layout cannot show everything at once. This is
the only accepted exception.

## Interaction and accessibility

- Fixed buttons need a visible icon, an `aria-label` and a title.
- Dialogs use `role="dialog"`, `aria-modal="true"`, an accessible title, a close
  button, Escape handling, and overlay click handling.
- Do not hide content behind `overflow: hidden` unless it is actually moved to
  another surface.
