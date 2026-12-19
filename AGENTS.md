# AGENTS.md — AI development rules for this repository

These rules apply to every frontend/backend change in this repo. Follow them unless an explicit user instruction overrides them.

## UX decision standard
- For an operational application like this call center, **general good-practice UX rules are the default standard** (information density, scannability, consistency, clear hierarchy, progressive disclosure, error prevention, responsive patterns, accessibility, and task efficiency). Do not depart from established UX practice unless the customer explicitly asks for a change.
- When a request conflicts with standard UX practice, do not simply agree. Explain what UX literature/established practice suggests, state the trade-offs for operators, and recommend the standard option first.
- The final decision belongs to the human customer; implement their choice after surfacing the UX guidance, and document intentional deviations from the default standard.

## Code organization and structure
- Code is written for humans first: optimize for clarity, readability, and maintainability. Use the clearest feature-oriented structure (colocate feature components/styles/types/API, descriptive names, obvious dependency direction, avoid clever abstractions and cross-feature deep imports, prefer small focused files).
- Dependency direction is **`src/app` → `src/features` → `src/shared`**. `src/shared` must not import from `src/app` or `src/features`; features must not import from `src/app`; features must not deep-import another feature.
- `src/app/`: bootstrap/composition (`EngineApp`, `Shell`), routing hook, theme, app preferences facade, store composition, realtime, and shell/layout CSS.
- `src/features/<feature>/`: feature UI components, feature `api.ts` endpoints, feature-specific CSS, and a public `index.ts` barrel. Cross-feature imports go through the feature barrel only; move reusable code to `src/shared` instead of reaching into another feature.
- `src/shared/api/`: shared axios/http client, auth header, in-flight GET dedupe, and error helpers. Feature `api.ts` files call this shared client; do not create a second axios instance.
- `src/shared/components/`, `src/shared/hooks/`, `src/shared/lib/`, `src/shared/store/`, `src/shared/types/`, `src/shared/styles/`: generic primitives, hooks, formatting/constants/phone/config/preferences/session/routing helpers, engine store factory/context, shared domain types, and base/token/component CSS.
- The engine store lives in `src/shared/store` as a factory/context with the stable `useEngineStore` selector API. `src/app/store.ts` is the composition root that injects feature API modules and theme callbacks; do not make `src/shared` import feature code.
- CSS is split by base/tokens/shared components/app shell/feature. Keep `src/app/styles/index.css` import order stable: it preserves the original cascade order and specificity. Feature CSS lives beside its feature; do not duplicate rules or leave dead files. Remove moved files from `src/engine` once relocated.

## Accessibility and keyboard-only use
- Use semantic HTML first: `button` for actions, `a[href]` for navigation, `header/main/footer/nav/aside`, lists for lists, tables for tabular data, `dl/dt/dd` for metadata.
- Every interactive control must be keyboard operable (`Tab`, `Enter`, `Space`, `Escape` where applicable) and have an accessible name (`aria-label`, visible label, or labelled control). Do not create `div`/`span` click handlers without a role and keyboard support.
- Icon-only buttons require `aria-label` + `title`/tooltip. Toggles/disclosures require `aria-expanded` and `aria-controls`.
- Use `aria-current="page"` for active navigation, `aria-pressed` for toggle filters, `aria-modal="true"` and `role="dialog"` with `aria-labelledby`/`aria-label` for dialogs.
- Never trap focus. Provide a visible `:focus-visible` style and adequate contrast for active/hover/focus/disabled states.
- Do not hide actionable content on small screens without an accessible alternative.

## Responsive and mobile behavior
- For horizontally scrolling data tables, choose table vs card/list fallback from the **actual available container width** (e.g. `ResizeObserver` / measured content width), not a fixed viewport breakpoint. Render the table only when the measured container fits the table's minimum width with zero horizontal scrolling; otherwise render cards.
- Render only one representation (table or cards) in the DOM at a time via conditional rendering based on the measured container width. Do not duplicate screen-reader content.
- Cards must contain the same relevant information and actions as the desktop table, with no horizontal page/table scrolling at any width.
- Container-width decisions must account for collapsible docks, sidebars, and 125% zoom (the available content width can change even when the window width does not).
- Test at minimum: `1440×900`, `1366×768`, `900×700`, `768×900`, `600×800`, and 125% zoom CSS viewports (`1536×864`, `1400×822`, `1093×614`), including dock expanded/collapsed states.

## Case detail viewport contract
- The case detail must fit the viewport with **no main-page scroll**. Never reintroduce a page-level scrollbar or overflow on case detail.
- Lists, diaries, maps, tables and long tiles scroll internally inside their own bounded containers (`min-height: 0`, `overflow-y: auto`) rather than pushing the page taller.
- Keep the compact carbodyshop summary in the main case detail; the map + shop table + slot picker live in the large popup.
- Preserve inline address editing, stale-workshop warnings, read-only/locked/closed behavior, and the existing stage → wrap-up/close flow.

## Dialogs and overlays
- Dialogs/popups must render via `createPortal(..., document.body)` so they cover the full viewport and are not clipped by transformed/overflow containers.
- Use fixed full-viewport backdrops, `role="dialog"`, `aria-modal="true"`, an accessible title, Escape-to-close, and backdrop click-to-close where appropriate.
- Do not interfere with the one-screen case layout or create double scrollbars.

## React StrictMode and network behavior
- Keep `<StrictMode>` enabled in `main.tsx`. Never fix duplicate calls by removing StrictMode.
- Deduplicate concurrent in-flight GET requests in `api.ts` (keyed by method, URL, stable params, auth, timeout/validator). Remove the entry when settled so later explicit refreshes still fetch fresh data; clear in-flight GETs after mutations.
- Shared polling (e.g. callbacks) must use a ref-counted single poller with one interval and one in-flight request per tick; clean up intervals/listeners on unmount.
- Make store `init()` and other app-level bootstrap calls single-flight. Use sequence guards for effects that trigger mutations (e.g. `openCase`) so StrictMode's first effect cannot duplicate writes.
- Effect dependency arrays must use primitive values (`hasMe`, ids, primitive settings) rather than unstable object identities that resubscribe/re-fetch on every realtime message.
- Realtime start/stop must be StrictMode-safe (defer teardown so the second setup can cancel it); verify only one app WebSocket is created.

## Route transitions and motion
- Keep the keyed route crossfade wrapper (`.cc-route-fade`) on shell routes; preserve the flex contract on `.cc-main-case > .cc-route-fade` so case detail height is unaffected.
- Route transitions must be opacity-only (no layout shifts), support hash navigation and browser back/forward, and stay within 100ms fade-out + 160ms fade-in (~260ms maximum). Do not remount the Shell on route changes.
- Rail collapse/expand motion must stay <= 180ms (ease-out) with icon entry <= 140ms; avoid bounce/overshoot and never delay input or controls.
- Motion is controlled by the persisted `callcenter.animations` UI preference (default on) applied as `html[data-animations='on'|'off']`. When off, skip route-fade timers and disable transitions/animations; expose the checkbox in Settings → Operations → Interface. Do not make motion depend solely on `prefers-reduced-motion`; the explicit operator preference is authoritative.

## Internationalization
- Every user-visible string must exist in both `src/i18n/locales/it.ts` and `src/i18n/locales/en.ts`. Keep key structures identical.
- Use `useTranslation()` in components; avoid hardcoded labels, tooltips, aria-labels, or error messages.

## Typography
- Self-host fonts only: bundle local woff2 via `@fontsource` packages (Inter for UI sans, JetBrains Mono for data/mono) or local files. Never add Google Fonts or any runtime external font CDN.
- Use the CSS tokens `--cc-font-ui` (Inter + system-ui/sans-serif fallback) and `--cc-font-mono` (JetBrains Mono + ui-monospace/monospace fallback). Do not hardcode font families outside these tokens; use `.cc-mono` / `.cc-input-mono` for data.
- Every `@font-face` must keep `font-display: swap` and cover Italian diacritics (`à è é ì ò ù`).
- Keep UI sans as the default for body, controls, headings, labels, notes, and buttons. Use mono selectively for data/identifiers only: phone numbers, license plate numbers, case/claim/external IDs, timestamps/durations, distances/counters, JSON editor, and numeric/tabular data where alignment matters. Never set whole screens, notes, labels, or buttons in mono.
- Apply `font-variant-numeric: tabular-nums` to numeric UI data: phones, distances, durations, counters, timestamps, and table numeric cells.
- Keep body and data text readable at 11–14px (compact metadata no smaller than 10px), and preserve the one-screen case detail/no-scroll contract and responsive queue table/cards at 125% zoom when changing typography.

## Client-side UI preferences
- Persist pure UI/operator preferences in `localStorage` under namespaced `callcenter.*` keys with safe `try/catch` access, validated parsing, and explicit defaults (for example: `callcenter.theme`, `callcenter.language`, `callcenter.workspaceNavCollapsed`, `callcenter.cockpitCollapsed`, `callcenter.animations`, `callcenter.settingsTab`, `callcenter.callsDirection`, `callcenter.queueFilter`).
- Preferences must survive reload and navigation but fall back safely when storage is unavailable, malformed, or contains an unknown value.
- Never persist sensitive or operational data as UI preferences (auth tokens/secrets, customer/case data, search queries, form drafts, API responses). Auth/session storage stays separate from visual preferences.

## Verification and environment
- Run `npm run typecheck` and `npm run build` after frontend changes. Run `npm run test:cs` when backend/contracts change.
- The web container copies source into the image (no bind mount). After frontend changes run:
  `docker compose up -d --build web`
  and verify against the running containers at `http://localhost:5173/`.
- Verify with headless Chrome across desktop, small-screen, and 125% zoom viewports: no main-page overflow on case detail, popup works, nav/top/bottom bars fit, work queue table/cards switch on measured container width with no horizontal scrolling, and StrictMode produces no duplicate in-flight GETs or sockets.
- Do not commit unless the user explicitly asks.
