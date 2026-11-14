# MyCarSafe Call Center

PoC di postazione operatore per un call center assicurativo: agenda delle pratiche,
scheda cliente/veicolo/sinistro, chiamata verso il cliente e storico chiamate da 3CX.
Il progetto contiene anche il dialer React e il bridge Node per la Call Control API di
3CX v20, che restano la base della parte telefonica.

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
  ws/prompts.ts             # risposte UI alle richieste esterne (POST /api/prompts)
  prompts/prompt-manager.ts # richieste in attesa, timeout e prima risposta valida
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
    call-history.ts         # CallHistoryView + fallback ReportCallLogData + journal
    call-journal.ts         # journal locale delle chiamate reali via Call Control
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

## PoC call center (postazione operatore)

`npm run dev` serve la nuova workspace operatore su <http://localhost:5173>: agenda
delle chiamate, scheda pratica, chiamata al cliente e storico chiamate.

- L’agenda è **finta** ed è in `src/workspace/data.ts` (7 pratiche, orari di oggi).
  Rappresenta il risultato della distribuzione automatica che in produzione arriverà
  dal BFF.
- La scheda mostra cliente, veicolo, sinistro, Car Body Center consigliato, vantaggi,
  scaletta di chiamata ed esito. “Chiama cliente” usa lo stesso flusso `makecall` del
  dialer, quindi parte dall’interno configurato in `PBX_EXTENSION`.
- Lo storico ha tre sorgenti reali, unite da `GET /api/calls/history?phone=…`:
  1. **3CX XAPI** (`CallHistoryView`), quando il Service Principal ha accesso alla
     **Configuration API** e un ruolo adeguato (es. System Owner).
  2. **Report CDR** (`ReportCallLogData/Pbx.GetCallLogData`), usato automaticamente
     quando `CallHistoryView` risponde `200` ma è vuota. Il filtro server-side è
     `contains(SourceCallerId,'…') or contains(DestinationCallerId,'…')`; in UI il
     badge è **3CX · CDR report**.
  3. **Call Control journal**: le chiamate realmente fatte dalla workspace vengono
     registrate dal BFF mentre 3CX ne segue gli stati (`ringing` → `dialing` →
     `active` → `ended`) e salvate in `data/call-journal.json`. Funziona anche se
     XAPI non è disponibile, quindi le chiamate di test compaiono comunque nella
     scheda con badge **3CX · Call Control**.
- Se non c’è né storico XAPI né una chiamata registrata, l’interfaccia mostra uno
  storico demo e lo segnala esplicitamente.
- In sviluppo Vite inoltra `/api` e `/ws` al BFF sulla 8787. Se la workspace viene
  servita da un’altra origine, impostare `VITE_API_BASE_URL`.
- Non avviare più processi o script con lo stesso `PBX_CLIENT_ID`: 3CX invalida i
  token precedenti quando ne emette uno nuovo. Un solo BFF attivo evita anche
  richieste inutili al PBX.

Fuori perimetro in questa PoC: autenticazione/ruoli, persistenza dell’agenda, regole di
distribuzione, sincronizzazione dello stato operatore, scrittura dell’esito nel CRM e
gestione delle chiamate in ingresso. Il journal Call Control registra le chiamate
fatte **da questa workspace**: le chiamate avviate direttamente dall’app 3CX o da altri
interni non passano da qui. Lo storico è inoltre correlato al **numero di telefono**,
non ancora alla singola pratica: se lo stesso cliente ha più sinistri, le chiamate
vengono condivise finché non si aggiunge un identificatore di pratica ai dati 3CX
(participant data/CRM) o una regola di correlazione.

## Test manuale 3CX (wget, senza retry)

Prima ferma il BFF: un nuovo token invalida quello precedente.

```bash
cd /home/frank/Src/digit/CRSF/call-center

# 1) DNS prima di qualsiasi richiesta
set -a; . ./.env; set +a
getent hosts "$PBX_HOST"

# 2) Un solo token, salvato in /tmp (non stamparlo nei log)
umask 077
wget -qO /tmp/3cx-token.json \
  --header='Content-Type: application/x-www-form-urlencoded' \
  --post-data="grant_type=client_credentials&client_id=${PBX_CLIENT_ID}&client_secret=${PBX_CLIENT_SECRET}&scope=${PBX_SCOPE:-xapi}" \
  "https://${PBX_HOST}/connect/token"

jq -r '.expires_in' /tmp/3cx-token.json
TOKEN=$(jq -r '.access_token' /tmp/3cx-token.json)

# 3) Verifica permessi XAPI (una GET economica)
wget -qO- \
  --header="Authorization: Bearer $TOKEN" \
  "https://${PBX_HOST}/xapi/v1/Defs?\$select=Id"

# 4) Storico del numero (ultime 10 cifre)
PHONE=3466932939
wget -qO- \
  --header="Authorization: Bearer $TOKEN" \
  --header='Accept: application/json' \
  "https://${PBX_HOST}/xapi/v1/CallHistoryView?\$top=20&\$orderby=SegmentStartTime%20desc&\$filter=contains(SrcDn,'${PHONE}')%20or%20contains(DstDn,'${PHONE}')%20or%20contains(SrcCallerNumber,'${PHONE}')%20or%20contains(DstCallerNumber,'${PHONE}')" | jq .
```

Oppure lo script equivalente, che fa esattamente una richiesta token, una a `/Defs` e
una a `CallHistoryView`:

```bash
./scripts/3cx-history.sh +393466932939
```

Lo script non ritenta e non stampa il token. Se `Defs` risponde `403`, controlla i
claim del token con:

```bash
node -e 'const c=JSON.parse(Buffer.from(process.argv[1].split(".")[1],"base64url")); console.log({unique_name:c.unique_name,role:c.role,roles:c.roles,MaxRole:c.MaxRole,scope:c.scope,sub:c.sub})' "$TOKEN"
```

`MaxRole` **non è presente in tutte le build 3CX**: se manca, non è un errore.
Contano il claim `role`/`roles` e, soprattutto, la risposta di `/xapi/v1/Defs`.
`role` che contiene solo `users` (o `MaxRole: users`) indica un Service Principal senza
ruolo System Owner: `CallHistoryView` continuerà a rispondere `403`.

Se `CallHistoryView` risponde `200` ma `value` è vuoto, su alcune build V20 lo storico
non è popolato in quella vista. Usa il report CDR (una sola GET, riusa lo stesso token):

```bash
FROM=$(date -u -d '7 days ago' +%Y-%m-%dT00:00:00Z)
TO=$(date -u +%Y-%m-%dT23:59:59Z)
REPORT="https://${PBX_HOST}/xapi/v1/ReportCallLogData/Pbx.GetCallLogData(periodFrom=${FROM},periodTo=${TO},sourceType=0,sourceFilter='',destinationType=0,destinationFilter='',callsType=1,callTimeFilterType=0,callTimeFilterFrom='0:00:0',callTimeFilterTo='0:00:0',hidePcalls=false)?\$top=200&\$orderby=StartTime%20desc"

wget -qO /tmp/3cx-report.json \
  --header="Authorization: Bearer $TOKEN" \
  --header='Accept: application/json' \
  "$REPORT"

jq --arg p "$PHONE" '
  (.value // [])[]
  | select(
      [.SourceCallerId, .DestinationCallerId, .SourceDn, .DestinationDn, .ActionDnCallerId]
      | map(tostring)
      | any(contains($p))
    )
  | {StartTime, Direction, Answered, SourceCallerId, SourceDn,
     DestinationCallerId, DestinationDn, TalkingDuration, RingingDuration,
     Status, Reason}
' /tmp/3cx-report.json
```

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
| `CALL_JOURNAL_FILE` | `data/call-journal.json` | Journal locale delle chiamate reali osservate via Call Control |
| `CALL_HISTORY_DAYS` | `90` | Finestra temporale del fallback `ReportCallLogData` |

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

### `GET /api/calls/history?phone=…`

Storico chiamate del cliente letto da 3CX XAPI (`/xapi/v1/CallHistoryView`).
Il telefono viene normalizzato sugli ultimi 10 caratteri numerici, così `+39…`,
`0039…` e `…` trovano lo stesso cliente.

```json
{
  "source": "3cx",
  "phone": "+393466932939",
  "calls": [
    {
      "id": "1234",
      "startedAt": "2026-11-11T15:42:00Z",
      "endedAt": "2026-11-11T15:44:00Z",
      "direction": "outbound",
      "phone": "+393466932939",
      "operator": "Giulia Ferri",
      "extension": "201",
      "durationSeconds": 118,
      "answered": true,
      "outcome": "Risposta",
      "recordingId": 90412
    }
  ]
}
```

`source` può essere:

- `3cx` — storico da `CallHistoryView`, eventualmente completato dal journal Call
  Control;
- `3cx-report` — `CallHistoryView` vuota, dati dal report CDR
  (`ReportCallLogData`), badge **3CX · CDR report**;
- `journal` — XAPI non disponibile, ma ci sono chiamate reali registrate via Call
  Control (badge **3CX · Call Control**);
- `unavailable` — nessuna fonte reale; la workspace mostra uno storico demo marcato
  “Demo”.

In tutti i casi di errore il campo `warning` spiega il motivo.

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

### `POST /api/prompts`

Endpoint pensato per un sistema esterno (tipicamente il PBX o un webhook) che deve
chiedere una decisione all’operatore e **attenderne la risposta**. La richiesta HTTP resta
aperta mentre il BFF invia un popup a tutte le postazioni collegate al `/ws`; la prima
risposta valida chiude il popup sulle altre postazioni e sblocca la risposta HTTP.

Richiesta:

```json
{
  "title": "Chiamata in ingresso",
  "question": "Da +393466932939. A quale interno inoltro?",
  "options": ["201", "202"],
  "timeoutMs": 30000,
  "meta": { "callId": 42, "caller": "+393466932939" }
}
```

- `options` è opzionale: se manca, il BFF usa gli interni scoperti da `/callcontrol`
  (con `PBX_ROUTE_TARGETS` come fallback, poi `PBX_EXTENSION`). Ogni voce può essere una
  stringa oppure `{ "value": "201", "label": "Interno 201" }`.
- `timeoutMs` è opzionale ed è limitato da `PROMPT_MAX_TIMEOUT_MS` (default 120 s).
- `allowCustom: true` permette all’operatore di digitare una risposta libera.
- `meta` viene restituito al browser nel popup, utile per correlare la chiamata.

Risposta quando l’operatore sceglie:

```json
{
  "ok": true,
  "requestId": "prompt-…",
  "answer": "201",
  "status": "answered",
  "at": "2026-11-12T14:30:05.000Z",
  "latencyMs": 4200
}
```

Timeout (`408`) o nessuna postazione connessa (`503`):

```json
{
  "ok": false,
  "requestId": "prompt-…",
  "status": "timeout",
  "error": "Nessuna risposta dall’operatore entro il tempo previsto."
}
```

Se `PROMPT_API_TOKEN` è impostato, il chiamante deve inviare lo stesso valore in
`X-Api-Token: …` oppure `Authorization: Bearer …`. Le richieste senza `Origin` (chiamate
server-to-server come il PBX) sono accettate dalla policy CORS.

Protocollo WebSocket aggiuntivo:

```json
// BFF -> browser
{ "type": "operator-prompt", "prompt": { "requestId": "…", "title": "…", "question": "…", "options": [], "allowCustom": false, "createdAt": "…", "expiresAt": "…" } }
{ "type": "operator-prompt-closed", "requestId": "…", "reason": "answered", "answer": "201", "at": "…" }

// browser -> BFF
{ "type": "operator-prompt-answer", "requestId": "…", "value": "201" }
{ "type": "operator-prompt-result", "requestId": "…", "ok": true, "answer": "201" }
```

Alla connessione (o riconnessione) il BFF reinvia i prompt ancora senza risposta, così un
refresh della postazione non perde la richiesta. Le richieste in sospeso vengono annullate
con `503` durante lo shutdown del server.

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
