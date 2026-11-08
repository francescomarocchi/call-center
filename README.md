# MyCarSafe Call Center

Dialer React + bridge Node per la Call Control API di 3CX v20.

Il browser **non** gestisce audio e **non** apre il WebSocket 3CX: chiede al backend di
avviare una chiamata. 3CX chiama prima l'interno configurato (es. `201`, cioè l'app 3CX sul
telefono), poi collega il numero composto quando l'interno risponde.

```
┌──────────────────────────────┐
│ React dialer                 │  ws://…/ws { type: "makecall" }
│ <mycarsafe-dialer> / React   │ ─────────────────────────────────┐
└──────────────────────────────┘                                  │
                                                                  ▼
                                                   ┌──────────────────────────┐
                                                   │ Node BFF (Express + ws)  │
                                                   │ - client secret          │
                                                   │ - OAuth token            │
                                                   │ - wss /callcontrol/ws    │
                                                   └────────────┬─────────────┘
                                                                │
                                                                ▼
                                                   ┌──────────────────────────┐
                                                   │ 3CX PBX                  │
                                                   │ rings interno 201        │
                                                   │ then dials destination   │
                                                   └──────────────────────────┘
```

## Perché serve un backend

Due limiti del browser rendono impossibile usare direttamente `3cx.js` nel frontend:

1. La `WebSocket` del browser non permette header custom, quindi non può inviare
   `Authorization: Bearer …` all'endpoint `/callcontrol/ws`.
2. `CLIENT_SECRET` non deve mai finire nel bundle JavaScript: chiunque potrebbe chiamare il
   PBX a nome vostro.

Il BFF tiene il segreto, autentica, mantiene un WebSocket per stato/eventi e fa da unico
punto di accesso. Il frontend è quindi un componente puro, embeddabile come microfrontend.
Anche il dialer usa un WebSocket (`/ws`) per inviare i comandi: il BFF li traduce nel
formato wire di 3CX (`/callcontrol/{interno}/makecall`) e apre per ogni chiamata un socket
dedicato verso il PBX, con un token nuovo.

## Struttura del backend

```
server/
  index.ts                  # adapter HTTP + WebSocket (endpoint, broadcast, CORS)
  threecx.ts                # Facade: compone i collaboratori e espone l'API usata dal BFF
  ws/commands.ts            # protocollo JSON del dialer -> comandi 3CX
  auth/token-provider.ts    # OAuth client-credentials e rinnovo token
  callcontrol/
    connection.ts           # Adapter/Factory del WebSocket 3CX + Observer
    command.ts              # Command pattern per le RPC (request/response)
    events.ts               # parser dei pacchetti/eventi 3CX
    wire.ts                 # tipi del wire 3CX
    pending-requests.ts     # correlazione RequestID -> risposta
    errors.ts               # ThreeCxError + utility
  calls/
    extensions.ts           # parser delle DN con type "Wextension"
    extension-directory.ts  # Repository/Observer degli interni (cache + refresh)
    participants.ts         # classificazione gambe e stati
    call-state.ts           # tipi e simple factory di CallState
    call-session.ts         # stato runtime di una chiamata uscente
    incoming-calls.ts       # stato chiamate in ingresso + routed (manager)
    outgoing-session.ts     # transizioni di stato della chiamata uscente
    hangup.ts               # Strategy + Command per la scelta della gamba da chiudere
    ids.ts                  # utility condivisa per gli id dei partecipanti
```

`ThreeCxClient` non conosce più il wire, la correlazione delle richieste, il caching degli
interni, lo stato delle chiamate in ingresso/routed o la strategia di hangup: sono
collaboratori separati in `callcontrol/` e `calls/`. La logica pura è coperta da test
(`npm test`, Node test runner via `tsx`). Le modifiche future dovrebbero aggiungere un caso
lì prima di toccare il ciclo di vita dei socket.

## Stato del frontend

Il dialer è un componente React. Lo stato di ogni istanza vive in uno store
[Zustand](https://zustand.docs.pmnd.rs/) creato da `src/dialer/createDialerStore.ts`
(numero, fase della chiamata, recenti, tema, chiamata in ingresso, stato PBX); le
selezioni derivate restano funzioni pure in `src/dialer/selectors.ts`. Il client
WebSocket condiviso e il protocollo del BFF restano in `src/api.ts`, fuori dallo
store, così più dialer embeddati condividono lo stesso socket ma non il proprio
stato locale.

## Avvio

```bash
npm install
cp .env.example .env     # poi inserisci il client secret
npm run dev
```

- Frontend: <http://localhost:5173>
- Backend: <http://localhost:8787>
- Health check: <http://localhost:8787/health>

Il file `.env` è già presente in questa cartella con i valori forniti, ed è escluso da git.
**Ruota comunque il client secret**: era in chiaro nei vecchi file `3cx.js` /
`receive-call.js` e in una conversazione.

### Variabili d'ambiente

| Variabile | Default | Descrizione |
| --- | --- | --- |
| `PORT` | `8787` | Porta del BFF |
| `PBX_HOST` | — | Host PBX, senza `https://` |
| `PBX_CLIENT_ID` | — | Client ID del Service Principal |
| `PBX_CLIENT_SECRET` | — | Client secret (solo backend) |
| `PBX_EXTENSION` | — (obbligatorio) | Interno da cui parte la chiamata. Deve essere controllato dal Service Principal. |
| `PBX_INCOMING_DID` | `390244401621` | DID delle chiamate in ingresso da offrire al dialer; vuoto = tutte |
| `PBX_ROUTE_TARGETS` | — (vuoto) | Fallback di emergenza se `GET /callcontrol` non è disponibile |
| `PBX_SCOPE` | `xapi` | Scope OAuth; vuoto per ometterlo |
| `CORS_ORIGINS` | `http://localhost:5173` | Origini frontend ammesse, separate da virgola. Le origini loopback (`localhost`, `127.0.0.1`, `[::1]`) su qualsiasi porta sono sempre ammesse. |
| `PBX_REQUEST_TIMEOUT_MS` | `15000` | Timeout risposta comandi WS |
| `PBX_TOKEN_TIMEOUT_MS` | `10000` | Timeout richiesta token |

## API del BFF

### `WS /ws`

Il dialer apre un WebSocket verso il BFF e invia un comando JSON:

```json
{
  "type": "makecall",
  "requestId": "8cd63508-e7e7-4ac2-84e8-c90dec1ece8b",
  "destination": "+393466932939"
}
```

Risposta di successo:

```json
{
  "type": "call-result",
  "requestId": "8cd63508-e7e7-4ac2-84e8-c90dec1ece8b",
  "ok": true,
  "destination": "+393466932939",
  "extension": "201",
  "result": null
}
```

Risposta di errore:

```json
{
  "type": "call-result",
  "requestId": "8cd63508-e7e7-4ac2-84e8-c90dec1ece8b",
  "ok": false,
  "error": "Numero non valido: usa da 1 a 32 caratteri tra cifre, +, * e #."
}
```

Il BFF inoltra il comando a 3CX usando esattamente lo stesso payload del vecchio
script funzionante `3cx.js`, senza campi aggiuntivi:

```json
{
  "Path": "/callcontrol/201/makecall",
  "RequestData": { "destination": "+393466932939" }
}
```

Il campo `result` è la risposta grezza di 3CX e può essere `null` (tipico quando l'interno
ha più dispositivi registrati).

Alla connessione il BFF invia anche lo stato corrente:

```json
{ "type": "status", "status": { "connected": true, "authenticated": true, "…": "…" } }
```

Durante la chiamata il BFF invia gli aggiornamenti di stato:

```json
{
  "type": "call-state",
  "state": {
    "phase": "ringing",
    "direction": "outgoing",
    "destination": "+393466932939",
    "extension": "201",
    "callId": 26,
    "participantId": 76,
    "status": "Dialing",
    "at": "2026-11-05T08:35:12.067Z"
  }
}
```

`phase` può essere:

- `ringing` — sta squillando l'interno che origina la chiamata
- `dialing` — l'interno ha risposto e 3CX sta chiamando il destinatario
- `active` — il destinatario ha risposto, la conversazione è attiva
- `ended` — il destinatario o l'interno ha chiuso la chiamata

Lo stato viene calcolato interrogando i partecipanti 3CX sul socket dedicato alla
chiamata (una volta al secondo) e viene diffuso a tutti i client del dialer connessi
al `/ws` del BFF.

### Riagganciare dal dialer

Quando la linea è occupata il dialer mostra il pulsante **Riaggancia**. Invia:

```json
{ "type": "hangup", "requestId": "…" }
```

Il BFF individua la chiamata attiva (in ingresso, inoltrata o uscente) e invia a 3CX:

```json
{
  "RequestID": "hangup-…",
  "Path": "/callcontrol/{dn}/participants/{id}/drop"
}
```

Il dialer riceve `{ "type": "hangup-result", "ok": true }` e pulisce subito l’interfaccia;
l’evento `Remove` di 3CX conferma poi la chiusura del leg.

### `GET /api/status`

```json
{
  "connected": true,
  "authenticated": true,
  "extension": "201",
  "pbxHost": "epic3cxtest.my3cx.it",
  "lastError": null,
  "pendingRequests": 0
}
```

Il dialer lo interroga ogni 15 secondi per mostrare lo stato del PBX.

### `GET /api/extensions`

Restituisce gli interni letti da `GET /callcontrol` (`type === "Wextension"`, esclusa la DN
dell'applicazione). Se la scoperta non è ancora riuscita, usa il fallback
`PBX_ROUTE_TARGETS`.

```json
{ "targets": ["201", "202"] }
```

### `GET /health`

Health check per container/orchestratori.

## Uso come microfrontend

### Custom element (drop-in, Shadow DOM)

```bash
npm run build
```

Output:

- `dist/dialer.js` — bundle IIFE autonomo (React incluso), registra `<mycarsafe-dialer>`
- `dist/index.js` — libreria ESM, React esterno
- `dist/index.d.ts` — tipi
- `dist-server/` — backend compilato

```html
<script src="https://tuo-cdn.example.com/mycarsafe/dialer.js" defer></script>

<mycarsafe-dialer
  api-base-url="https://callcenter-api.example.com"
  title="MyCarSafe"
  subtitle="Componi un numero e avvia la chiamata"
  theme="auto"
></mycarsafe-dialer>

<script>
  const dialer = document.querySelector('mycarsafe-dialer');

  dialer.addEventListener('mycarsafe:call-started', (event) => {
    console.log('Chiamata avviata', event.detail);
  });

  dialer.addEventListener('mycarsafe:call-error', (event) => {
    console.error('Errore chiamata', event.detail.message);
  });

  dialer.addEventListener('mycarsafe:theme-change', (event) => {
    console.log('Nuovo tema', event.detail.theme);
  });
</script>
```

Il componente usa Shadow DOM: il CSS non esce e non entra. Il tema si controlla con
l'attributo `theme`:

```html
<mycarsafe-dialer theme="auto"></mycarsafe-dialer>
<!-- auto | light | dark -->
```

- `auto` segue la preferenza di sistema (`prefers-color-scheme`)
- `light` / `dark` forzano il tema
- la scelta fatta dall'utente viene salvata in `localStorage` (`theme-storage-key` per cambiare la chiave)
- al mount la preferenza salvata ha precedenza sul valore iniziale dell'attributo; una shell può
  comunque forzare il tema in qualsiasi momento con `dialer.setAttribute('theme', 'light')`
  (la scelta viene salvata)
- quando l'utente cambia tema, il componente aggiorna l'attributo sull'host e emette
  `mycarsafe:theme-change` con `detail.theme`

La palette è definita in `src/styles/dialer.css`; per colori completamente custom conviene
partire da quel file (o estendere i due temi già inclusi) e ricompilare.

Attributi supportati: `api-base-url`, `title`, `subtitle`, `storage-key`, `theme`,
`theme-storage-key`.

### Pulsante launcher nella shell

Il componente è solo la card del dialer: il pulsante che la apre appartiene alla shell. Questo
è il pattern usato anche nella demo (`npm run dev`):

```html
<button id="dialer-launcher" aria-controls="dialer-panel" aria-expanded="false">
  Chiama
</button>

<div id="dialer-panel" hidden>
  <mycarsafe-dialer
    api-base-url="https://callcenter-api.example.com"
    title="MyCarSafe"
  ></mycarsafe-dialer>
</div>

<script src="https://tuo-cdn.example.com/mycarsafe/dialer.js" defer></script>
<script>
  const launcher = document.getElementById('dialer-launcher');
  const panel = document.getElementById('dialer-panel');

  launcher.addEventListener('click', () => {
    const open = panel.hidden;
    panel.hidden = !open;
    launcher.setAttribute('aria-expanded', String(open));
  });
</script>
```

Usare `hidden` invece di rimuovere l'elemento mantiene montato il dialer, quindi numero
composto, lista recenti e stato del PBX non vengono persi quando lo chiudi.

Esempio completo e funzionante: `examples/shell.html` (dopo `npm run build`, servilo con un
qualsiasi static server dalla root del progetto).

### Personalizzazione del tema dalla shell

Il tema può essere cambiato dall'esterno scrivendo l'attributo:

```js
document.querySelector('mycarsafe-dialer').setAttribute('theme', 'light');
```

Quindi un theme switcher della shell può controllare sia il proprio tema sia quello del
dialer, senza entrare nello Shadow DOM.

### Libreria ESM / host già in React

```tsx
import { Dialer, mountDialer } from 'mycarsafe-call-center';

// Direttamente come componente React
<Dialer apiBaseUrl="https://callcenter-api.example.com" title="MyCarSafe" />;

// Oppure mount imperativo (Vue/Solid/vanilla)
const dispose = mountDialer(document.getElementById('dialer')!, {
  apiBaseUrl: 'https://callcenter-api.example.com',
  onCallStarted: (result) => console.log(result),
});
```

`apiBaseUrl` vuoto/omesso significa stessa origine: se il frontend è servito dietro lo stesso
reverse proxy del BFF, non serve configurare nulla. In caso contrario aggiungi l'origine del
frontend a `CORS_ORIGINS`.

## Come funziona la chiamata

1. Il dialer invia `{ type: "makecall", destination }` sul WebSocket `/ws` del BFF.
2. Il BFF valida il numero, richiede un token nuovo e apre un WebSocket 3CX dedicato alla
   chiamata. Deve essere un token nuovo: quando 3CX emette un token per lo stesso client,
   i token precedenti non sono più validi per i nuovi handshake.
3. Sul socket dedicato invia lo stesso payload dello script funzionante `3cx.js`, senza
   `RequestID` né altri campi aggiuntivi:

   ```json
   {
     "Path": "/callcontrol/201/makecall",
     "RequestData": { "destination": "+393466932939" }
   }
   ```

4. Il BFF conferma l'avvio sul WebSocket del dialer appena il comando è stato inviato a 3CX.
   Il socket dedicato resta aperto per la durata della chiamata, come fa `3cx.js`.
5. 3CX chiama l'interno `201` (app 3CX sul telefono). Rispondendo, parte la chiamata verso
   la destinazione.

Il WebSocket di stato riconnette automaticamente con backoff esponenziale e rinnova il
token alla scadenza. Le aperture dei socket (token + handshake) sono serializzate, così due
chiamate simultanee non si invalidano il token a vicenda.

## Chiamate in ingresso

Il BFF mantiene un WebSocket persistente verso 3CX per ricevere le chiamate in ingresso
sulla DN dell'applicazione (`PBX_APP_DN`, per default il `PBX_CLIENT_ID`, quindi `a21`).

Flusso:

1. 3CX invia un evento `event_type: 0` per un partecipante, ad esempio
   `/callcontrol/a21/participants/96`.
2. Il BFF legge il partecipante con `/callcontrol/a21/participants/96` per conoscerne
   `status`, `party_did`, `callid` e i dati del chiamante.
3. Se lo stato è `Ringing` e il DID corrisponde a `PBX_INCOMING_DID`, il BFF invia al
   dialer:

   ```json
   {
     "type": "incoming-call",
     "call": {
       "participantId": 96,
       "sourceDn": "a21",
       "callId": 32,
       "callerId": "+393466932939",
       "did": "390244401621",
       "targets": ["201", "202"]
     }
   }
   ```

4. Il dialer mostra la chiamata e l’operatore sceglie uno degli interni scoperti
   automaticamente da `GET /callcontrol` (con `PBX_ROUTE_TARGETS` come fallback).
5. Il dialer invia `{ "type": "divert-call", "participantId": 96, "destination": "201" }`
   al BFF.
6. Il BFF esegue il comando corretto di 3CX v20:

   ```json
   {
     "RequestID": "divert-…",
     "Path": "/callcontrol/a21/participants/96/routeto",
     "RequestData": {
       "destination": "201",
       "reason": "BasedOnDID",
       "timeout": 60
     }
   }
   ```

   Si usa `routeto` e non `divert` perché il Route Point `a21` risponde subito al
   chiamante: quando l’operatore sceglie l’interno il leg è già `Connected`, mentre
   `divert` accetta solo leg `Ringing` e restituisce `422`.

7. Se il comando riesce, la chiamata viene inoltrata all’interno scelto. L’evento
   `event_type: 1` (Remove) chiude il pannello nel dialer.

Il vecchio `receive-call.js` non funzionava perché mandava
`Path: "/callcontrol/a21/participants/96"` (senza azione), usava
`RequestData: { action: "divert", … }` e `RequestId` invece di `RequestID`. È stato
corretto come esempio standalone, ma l’app usa il flusso del BFF qui sopra.

## Note di produzione

- Metti il BFF dietro HTTPS e, se il dialer è pubblico, aggiungi autenticazione/autorizzazione
  al BFF (il client 3CX non deve essere usabile da chiunque trovi l'URL).
- Limita `CORS_ORIGINS` ai domini reali.
- Non committare `.env`. Ruota il client secret se è stato condiviso.
- Se il reverse proxy serve frontend e `/api` dallo stesso host, non serve CORS.
- Il reverse proxy deve inoltrare anche l'upgrade WebSocket su `/ws` (stesso host del BFF).
- `PBX_EXTENSION` deve essere un interno controllato dal Service Principal, altrimenti
  `makecall` risponde `403`/`422`.
- La scoperta degli interni usa `GET /callcontrol` e filtra `type === "Wextension"`; la
  DN del Service Principal (`a21`) e i route point sono esclusi.
