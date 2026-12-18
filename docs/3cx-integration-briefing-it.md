# MyCarSafe Call Center — Documento tecnico per integrazione 3CX

**Data:** 18 dicembre 2026  
**Oggetto:** Specifiche tecniche e funzionali, stato dell'integrazione 3CX, stack tecnologico e canali di comunicazione  
**Destinatari:** Supporto tecnico 3CX, team di progetto

---

## 1. Specifiche tecniche e funzionali del progetto

### 1.1 Contesto e obiettivo

**MyCarSafe Call Center** è una postazione operatore (CRM / contact center) per la gestione di pratiche assicurative (AXA, GENERALI, UNIPOL) e delle relative chiamate verso e dai clienti.

L'applicazione consente agli operatori di:

- lavorare una coda di pratiche assicurative, filtrarle, cercarle e bloccarne una in lavorazione;
- riconoscere telefonicamente il chiamante e associarlo alla pratica corretta;
- aprire e bloccare una pratica durante la gestione della chiamata;
- chiamare il cliente dal browser (click-to-call);
- registrare l'esito della chiamata e il feedback sulla pratica (wrap-up);
- pianificare ricontatti e ricevere promemoria;
- visualizzare chiamate in arrivo, chiamate in attesa in coda e notifiche di chiamata mentre si è occupati;
- mettere in pausa/riprendere la propria disponibilità;
- consultare lo storico chiamate riconciliato con i CDR 3CX;
- cercare carrozzerie convenzionate, calcolare la distanza di percorrenza e prenotare uno slot appuntamento in chiusura pratica.

Il progetto è composto da:

- **Frontend operatore**: interfaccia web React/TypeScript;
- **Backend applicativo**: servizio .NET 10 che espone API REST, canale realtime WebSocket e integra 3CX;
- **Database**: MySQL;
- **PBX**: 3CX on-premise (V20), che resta proprietario di media, code, registrazioni, MOH e instradamento finale.

### 1.2 Architettura generale

```text
                     ┌─────────────────────────────────┐
                     │        Browser operatore        │
                     │  React + TypeScript + Zustand   │
                     │  REST /api + WebSocket /ws      │
                     └───────────────▲─────────────────┘
                                     │ HTTPS / WSS
                     ┌───────────────┴─────────────────┐
                     │       CallCenter.Core (.NET)    │
                     │  Minimal API + EF Core/MySQL    │
                     │  Realtime hub /ws               │
                     │  Telephony edge (PbxEdge)       │
                     │  CDR ingestion / prompt manager │
                     └──────┬──────────────────┬───────┘
                            │                  │
               ┌────────────▼──────┐   ┌───────▼─────────────────────┐
               │       MySQL 8     │   │        3CX PBX V20          │
               │ pratiche, chiamate│   │ Call Control WS + XAPI +    │
               │ operatori, CDR    │   │ CFD RoutePoint + code 805   │
               └───────────────────┘   └─────────────▲───────────────┘
                                                       │
                                    3CX CFD (C#) ──────┘
                                    POST /api/prompts
```

- Il backend è l'**unico componente** che dialoga con 3CX: le credenziali 3CX non sono mai esposte al browser.
- 3CX mantiene la titolarità di media, code, MOH e distribuzione delle chiamate in coda; il backend decide a quale interno instradare una chiamata in ingresso e mantiene il registro locale delle chiamate.
- Il browser comunica solo con il backend (REST + WebSocket).

### 1.3 Funzionalità principali

| Area | Funzionalità |
|---|---|
| **Coda di lavoro** | Elenco pratiche per compagnia assicurativa, filtri, ricerca, blocco della prossima pratica |
| **Dettaglio pratica** | Anagrafica cliente, indirizzo strutturato con geocodifica, veicolo, sinistro, storico chiamate, diario, azioni di chiamata e chiusura |
| **Chiamate in ingresso** | Riconoscimento chiamante, match con pratica, banner chiamata in arrivo, selettore pratica in caso di più corrispondenze, notifica "chiamato mentre occupato" |
| **Chiamate in uscita** | Click-to-call dal dettaglio pratica tramite l'interno dell'operatore, tracciamento stato fino alla chiusura |
| **Wrap-up** | Riepilogo chiamata, esito pratica, ricontatto, appuntamento, numero sinistro; blocco temporaneo post-chiamata |
| **Pausa operatore** | Pausa/ripresa che esclude l'operatore dal routing del backend e aggiorna lo stato coda 3CX |
| **Agenda ricontatti** | Pianificazione e promemoria dei ricontatti |
| **Storico chiamate / CDR** | Registro locale delle chiamate arricchito con riconciliazione periodica dei CDR 3CX |
| **Carrozzerie e appuntamenti** | Ricerca carrozzerie convenzionate per compagnia entro distanza massima di percorrenza, mappa, selezione slot e prenotazione esclusiva alla chiusura pratica |
| **Configurazione** | Impostazioni runtime (finestra chiamate, tentativi massimi, wrap-up, distanza massima, promemoria, ecc.) e anagrafica carrozzerie |
| **Autenticazione** | Cognito (JWT) in produzione; modalità `Dev` tramite header per sviluppo locale |
| **Interfaccia** | Italiano/inglese, tema chiaro/scuro, layout responsive, accessibilità da tastiera |

### 1.4 Modello dati principale (MySQL)

Tabelle principali: `insurances`, `operators`, `operator_extensions`, `cases`, `case_notes`, `case_callbacks`, `call_records`, `call_segments`, `carbodyshops`, `carbodyshop_insurances`, `carbodyshop_appointments`, `app_settings`, `shared_state`.

`call_records` contiene il registro locale delle chiamate (direzione, stato, orari, operatore, interno, identificativi 3CX, esito). `call_segments` contiene i segmenti CDR usati per la riconciliazione.

### 1.5 Flussi funzionali e integrazione con 3CX

#### Chiamata in ingresso su DID

```text
Chiamante
  → 3CX RoutePoint / script CFD SimpleRoute
  → POST /api/prompts (backend)
  → risoluzione chiamante → pratica → proprietario/pool → interno
  → creazione record chiamata + tracker
  → evento WS "incoming-call" all'operatore
  → instradamento all'interno, oppure coda 805 come fallback
```

- Lo script CFD risponde alla chiamata e avvia il Music on Hold mentre il backend decide l'instradamento.
- Il backend restituisce subito l'interno scelto; non attende più un click di consenso dell'operatore.
- Se più pratiche corrispondono al numero, la chiamata viene comunque instradata e l'operatore riceve il selettore pratica.
- Se il proprietario della pratica è occupato, la chiamata va a un altro operatore disponibile o alla coda `805`; il proprietario riceve la notifica `call-waiting`.
- L'operatore può rifiutare/terminare la chiamata dall'interfaccia (comando `drop`/`Pbx.DropCall`) e collegare una chiamata attiva a una pratica.

#### Chiamata consegnata dalla coda 805

- Le chiamate della coda non passano da `/api/prompts`.
- Il backend monitora gli interni operatori: gli eventi Call Control generano il banner di chiamata live (`reason: QUEUE_CALL`).
- Il tracking segue la chiamata tramite lo snapshot condiviso XAPI `ActiveCalls` fino al termine; il wrap-up si apre quando la chiamata scompare dallo snapshot.

#### Chiamata in uscita (click-to-call)

```text
Dettaglio pratica → POST /api/calls/outbound
  → elenco dispositivi registrati dell'interno
  → makecall specifico per dispositivo (desktop/Windows prima, poi gli altri)
  → squilla il telefono dell'operatore
  → l'operatore risponde
  → 3CX chiama il cliente
  → eventi WS outbound-call / call-state / call-ended
  → wrap-up
```

- Il flusso usa l'endpoint `makecall` specifico del dispositivo (il vecchio `makecall` sul DN restituiva "call transfer failed").
- Se un dispositivo rifiuta o non compare una gamba chiamata entro il grace period, viene provato il dispositivo successivo.

#### Pausa operatore

- `PUT /api/me/pause` imposta il flag di pausa nel backend (esclusione dal routing applicativo) e chiama XAPI `PATCH /xapi/v1/Users({id})` con `QueueStatus: LoggedOut` (o `LoggedIn` alla ripresa).

#### Wrap-up

- Al termine della chiamata il backend invia `call-ended`; l'interfaccia apre il dialog di wrap-up.
- Il backend applica un blocco di wrap-up (`WRAP_UP_SECONDS`, default 120 s) per non interrompere l'operatore con nuove chiamate instradate dal backend.
- Il tempo di wrap-up della coda 3CX va allineato allo stesso valore per le chiamate consegnate dalla coda.

#### Riconciliazione CDR

- `CdrIngestionService` legge periodicamente `ReportCallLogData` con finestra sovrapposta.
- Raggruppa i segmenti CDR per `MainCallHistoryId`/`CallHistoryId` e associa il record locale per history id, call id o fallback numero+orario.
- Arricchisce i record già creati dal backend con esito, tempi di coda/squillo/conversazione, motivo di terminazione e segmenti dettagliati; non crea record per traffico PBX arbitrario.

---

## 2. Stato attuale dell'integrazione con 3CX

### 2.1 Integrazione operativa

L'integrazione con 3CX V20 è funzionante e copre i seguenti aspetti:

| Funzionalità | Stato |
|---|---|
| Autenticazione OAuth client-credentials | Implementata, token in cache con rinnovo automatico |
| Call Control WebSocket persistente | Implementato, con riconnessione e correlazione request/response |
| Riconoscimento chiamate in ingresso su DID via script CFD `SimpleRoute.cs` | Implementato |
| Routing verso interno operatore / fallback coda 805 | Implementato |
| Rilevamento chiamate consegnate dalla coda 805 | Implementato tramite eventi Call Control + snapshot XAPI |
| Chiamata in uscita click-to-call su dispositivo specifico | Implementato |
| Rifiuto/terminazione chiamata (drop) | Implementato via Call Control / XAPI `Pbx.DropCall` |
| Pausa/ripresa e stato coda 3CX | Implementata tramite `QueueStatus` |
| Stato live chiamate | Snapshot condiviso XAPI `ActiveCalls` (1 richiesta/s solo con chiamate tracciate, 0 quando inattivo) + refresh immediato su eventi Call Control |
| Riconciliazione CDR | Implementata via XAPI `ReportCallLogData` ogni 2 minuti |
| Consultazione code e agenti / gestione agenti coda | Implementata via XAPI (`Queues`, `Agents`) |

### 2.2 Configurazione 3CX prevista

- Client API 3CX con accesso Call Control e scope `xapi`.
- Interni operatori (`201`, `202`, …) inseriti in **Additional extensions to monitor** sul client API, necessario per ricevere gli eventi Call Control sugli interni.
- Coda `805` configurata come coda di fallback.
- Script CFD `SimpleRoute.cs` caricato sul flux del DID in ingresso.
- Proprietà del routing: un solo responsabile dell'instradamento. Con lo script CFD è previsto `PBX_AUTOROUTE=false` lato backend, così il listener C# non instrada in parallelo.
- `Wrap-Up Time` della coda 3CX allineato a `WRAP_UP_SECONDS` del backend.

### 2.3 Limiti e punti di attenzione attuali

- **Un solo processo API può usare lo stesso `PBX_CLIENT_ID`**: 3CX invalida il token precedente. L'architettura attuale prevede una singola istanza del connettore 3CX.
- **Stato live**: lo snapshot XAPI `ActiveCalls` restituisce l'elenco completo; il monitor condiviso effettua una richiesta al secondo solo mentre almeno una chiamata è tracciata e si ferma quando non ci sono chiamate. Gli eventi Call Control risvegliano subito il monitor.
- **CDR**: `ReportCallLogData` viene interrogato ogni 2 minuti con pagine fino a 500 righe (fino a 40 pagine); il backfill iniziale di 24 ore è il carico più pesante. Il push CDR via TCP passivo è il miglioramento previsto per ridurre il carico di reporting.
- **Pausa e coda**: `QueueStatus` è globale sulla coda. Se l'operatore è l'unico agente della coda `805`, metterlo in pausa svuota la coda e 3CX non trattiene i chiamanti (comportamento nativo di 3CX); servirebbe un agente fittizio o un flusso CFD di attesa.
- **Ripresa chiamate in attesa dalla UI**: la distribuzione delle chiamate in coda resta di 3CX; il frontend non può prelevare manualmente una chiamata in attesa.
- **Stato "in attesa" (hold)**: né lo stato partecipante Call Control né XAPI `ActiveCalls` riportano lo stato di hold sulla gamba dell'agente; lo stato `Held` del tracker è di fatto non utilizzato su questo PBX.
- **`QueueStatus` patch**: può fallire se il client API non ha i permessi; in tal caso la UI mostra un avviso e la pausa applicativa continua a proteggere le chiamate instradate dal backend.
- **URL script CFD**: nello script attuale `PromptUrl` punta a un tunnel temporaneo Cloudflare; in produzione va sostituito con l'host stabile del backend mantenendo il path `/api/prompts`.
- **Stato dell'ambiente**: attualmente l'installazione è su singola istanza API in Docker Compose, con configurazione di integrazione/demo; per la produzione vanno definiti hosting stabile, TLS, segreti e autenticazione Cognito.

### 2.4 Punti su cui chiediamo supporto/chiarimento a 3CX

1. Conferma delle **best practice 3CX V20** per lo stato live delle chiamate su interni operatore: l'approccio evento-only via Call Control ha mostrato problemi di ordinamento/completezza degli eventi; confermare se esiste un modo supportato per ottenere stato gamba affidabile senza polling XAPI `ActiveCalls`.
2. Limiti e **rate limit raccomandati** per XAPI `ActiveCalls`, `ReportCallLogData`, `Queues`/`Agents` e `PATCH Users QueueStatus`.
3. Modalità supportata per **CDR push TCP passivo** e come correlare i record CDR (`MainCallHistoryId`/`CallHistoryId`) senza polling di report.
4. Gestione della **pausa con coda e unico agente**: conferma della soluzione consigliata (agente fittizio, CFD di attesa o altra configurazione nativa).
5. Eventuale supporto a **stato hold** e a **controllo per-coda** dello stato agente.
6. Permessi/API corretti per `Pbx.DropCall` e `PATCH Users({id}) QueueStatus` sul client API usato.
7. Conferma della configurazione di **Additional extensions to monitor** necessaria per gli eventi Call Control sugli interni.

---

## 3. Linguaggio di programmazione e stack tecnologico

### 3.1 Frontend CRM / postazione operatore

| Componente | Tecnologia |
|---|---|
| Linguaggio | **TypeScript** |
| Framework UI | **React 19** |
| Build tool | **Vite 8** |
| State management | **Zustand 5** |
| HTTP client | **axios** |
| Internazionalizzazione | **i18next / react-i18next** |
| Mappe | **Leaflet** con tile OpenStreetMap |
| Font | Inter e JetBrains Mono self-hosted (`@fontsource`) |
| Test/qualità | TypeScript typecheck, build Vite |

### 3.2 Backend applicativo

| Componente | Tecnologia |
|---|---|
| Linguaggio | **C#** |
| Runtime / framework | **.NET 10**, ASP.NET Core Minimal APIs |
| Accesso dati | **Entity Framework Core 9** + **Pomelo MySQL** |
| Database | **MySQL 8.4** |
| Realtime | WebSocket autenticato su `/ws` |
| Autenticazione | JWT Cognito (validazione bearer) / modalità Dev |
| Test | **xUnit** |
| Containerizzazione | Docker / Docker Compose |
| Organizzazione | Vertical slices (`Features/<Feature>/Endpoint + Domain + Infrastructure`) |

Il backend è un servizio standalone e non modifica il CRM esistente (`mycarsafe-ng-be`); riusa le convenzioni organizzative (Cognito, MySQL, minimal API).

### 3.3 Script lato PBX 3CX

- **Call Flow Designer (CFD) in C#**: `backend/pbx/SimpleRoute.cs`, compilato contro gli assembly `CallFlow`/`TCX` presenti sul PBX 3CX. Non fa parte del build .NET del backend.

### 3.4 Struttura del backend

| Progetto | Responsabilità |
|---|---|
| `CallCenter.Contracts` | Contratti evento/comando PBX, messaggi realtime, enum e limiti condivisi |
| `CallCenter.Realtime` | Porta `IRealtimePublisher` e hub WebSocket locale |
| `CallCenter.PbxEdge` | Edge 3CX: token OAuth, socket Call Control, XAPI/ActiveCalls, code, router chiamate in ingresso, tracker live, registri stato operatore |
| `CallCenter.Core` | Host web, API, EF Core/MySQL, routing, prompt, impostazioni, CDR, implementazione porte edge |

---

## 4. Sistemi, tecnologie e modalità di comunicazione per l'integrazione 3CX

### 4.1 Canali di comunicazione

| Canale | Direzione | Protocollo / endpoint | Autenticazione | Uso |
|---|---|---|---|---|
| OAuth 3CX | Backend → 3CX | HTTPS `POST https://{PBX_HOST}/connect/token` | `client_credentials` (`client_id`, `client_secret`, scope `xapi`) | Ottenere e rinnovare il token, in cache |
| Call Control WebSocket | Backend ↔ 3CX | WSS `wss://{PBX_HOST}/callcontrol/ws` | `Authorization: Bearer <token>` | Eventi partecipanti, richieste/risposte correlate da `RequestID`, rilevamento chiamate da coda |
| Call Control REST | Backend → 3CX | HTTPS `/callcontrol/{dn}/devices`, `/callcontrol/{dn}/devices/{deviceId}/makecall`, `/callcontrol/{dn}/participants`, `/callcontrol/{dn}/participants/{id}/routeto`, `.../drop`, `/callcontrol/{dn}/makecall` | Bearer token | Scoperta dispositivi, click-to-call, fallback partecipanti, routing opzionale, drop |
| XAPI ActiveCalls | Backend → 3CX | HTTPS `GET https://{PBX_HOST}/xapi/v1/ActiveCalls` | Bearer token | Snapshot condiviso dello stato chiamate live (polling 1 s solo con chiamate attive, refresh su eventi) |
| XAPI DropCall | Backend → 3CX | HTTPS `POST /xapi/v1/ActiveCalls({id})/Pbx.DropCall` | Bearer token | Chiusura chiamata attiva |
| XAPI ReportCallLogData | Backend → 3CX | HTTPS `GET /xapi/v1/ReportCallLogData/...` | Bearer token | Riconciliazione CDR periodica |
| XAPI QueueStatus | Backend → 3CX | HTTPS `PATCH /xapi/v1/Users({id})` con `{ "QueueStatus": "LoggedIn" \| "LoggedOut" }` | Bearer token | Pausa/ripresa disponibilità in coda |
| XAPI Code e agenti | Backend ↔ 3CX | HTTPS `GET /xapi/v1/Queues`, `GET /xapi/v1/Queues(...)/Agents`, aggiornamento agenti | Bearer token | Consultazione code e gestione agenti |
| XAPI Peers/Users | Backend → 3CX | HTTPS `GET /xapi/v1/Peers`, `GET /xapi/v1/Users` | Bearer token | Risoluzione utenti/interni |
| Prompt API | **3CX PBX → Backend** | HTTPS `POST https://{API_HOST}/api/prompts` (header `X-Api-Token` o `Authorization: Bearer`) | Token condiviso `PROMPT_API_TOKEN` | Decisione di instradamento chiamata in ingresso |
| API operatore | Browser ↔ Backend | HTTPS REST `/api/...`, WSS `/ws` | Cognito Bearer token (o `X-Dev-User` in Dev) | Dati applicativi e notifiche realtime |

### 4.2 Dettaglio Call Control WebSocket

- Connessione persistente singola verso `/callcontrol/ws` con Bearer token.
- Messaggi in ingresso: eventi partecipante (`upsert`/`remove`), risposte correlate tramite `RequestID`.
- Comandi inviati: `routeto`, `drop`, `makecall` (via endpoint dispositivo), interrogazioni partecipanti.
- Riconnessione automatica con backoff esponenziale (fino a 30 s di default).
- Gli eventi partecipante innescano l'aggiornamento immediato dello snapshot XAPI condiviso e alimentano il rilevamento delle chiamate consegnate dalla coda.

### 4.3 Dettaglio chiamata in ingresso (PBX → backend)

Lo script CFD `SimpleRoute.cs`:

1. risponde alla chiamata sul RoutePoint e avvia il Music on Hold;
2. raccoglie il numero chiamante e gli interni registrati;
3. invia `POST /api/prompts` con `options` (interni disponibili), timeout e `meta` (caller, DN, callId, history id);
4. il backend risolve `chiamante → pratica → proprietario/pool → interno` e risponde immediatamente con `answer` (interno scelto);
5. lo script instrada la chiamata all'interno; se non c'è risposta o risposta non valida, fallback alla coda `805`;
6. il backend crea il record chiamata, avvia il tracker e notifica l'operatore via `/ws`.

### 4.4 Chiamata in uscita

1. L'operatore avvia il click-to-call dal dettaglio pratica (`POST /api/calls/outbound`).
2. Il backend apre il socket Call Control, interroga `GET /callcontrol/{extension}/devices`.
3. Invia `POST /callcontrol/{extension}/devices/{deviceId}/makecall` in ordine di priorità (desktop/Windows prima, poi Mobile/altri; priorità personalizzabile con `PBX_OUTBOUND_DEVICE`).
4. Il telefono dell'operatore squilla; alla risposta 3CX chiama il cliente.
5. Il tracking usa lo snapshot XAPI `ActiveCalls`; se non compare una gamba entro il grace period per dispositivo, prova il dispositivo successivo.
6. Gli eventi `outbound-call`, `call-state`, `call-ended` aggiornano l'interfaccia fino al wrap-up.

### 4.5 Requisiti di rete e sicurezza

- **Backend → 3CX**: accesso HTTPS/WSS in uscita sulla porta 443 verso `PBX_HOST` (token, Call Control, XAPI).
- **3CX → Backend**: accesso HTTPS in ingresso sulla porta 443 dal PBX verso l'host backend, path `/api/prompts` (attualmente tramite tunnel temporaneo Cloudflare, da sostituire con host stabile).
- **Browser → Backend**: HTTPS/WSS sulla porta pubblica dell'applicazione (in sviluppo locale Vite su 5173, API su 8080).
- **Credenziali**: `PBX_CLIENT_SECRET` e `PROMPT_API_TOKEN` restano lato server; il browser non riceve mai credenziali 3CX.
- **TLS**: obbligatorio in produzione per tutti i canali (HTTPS/WSS).
- Tutte le API applicative richiedono autenticazione (Cognito JWT in produzione; header Dev solo in sviluppo).

### 4.6 Parametri di configurazione rilevanti

Le variabili sono impostate lato backend (nessun segreto nel documento):

```text
PBX_HOST                      host 3CX (senza https://)
PBX_CLIENT_ID/SECRET/SCOPE    credenziali API client 3CX (scope xapi)
PBX_APP_DN                    DN applicativo che riceve le chiamate in ingresso
PBX_INCOMING_DID              DID da instradare (vuoto = tutte)
PBX_AUTOROUTE                 true = instrada il listener C#; false = instrada lo script CFD (previsto con SimpleRoute.cs)
PROMPT_API_TOKEN              token condiviso per POST /api/prompts
PROMPT_FALLBACK_QUEUE_DN      coda di fallback (allineata a FallbackQueueDN, default 805)
WRAP_UP_SECONDS               durata wrap-up (allineare al Wrap-Up Time della coda 3CX)
CDR_INGESTION_INTERVAL_SECONDS    intervallo ingest CDR (default 120)
CDR_INGESTION_INITIAL_LOOKBACK_MINUTES   backfill iniziale CDR (default 1440)
PBX_OUTBOUND_DEVICE           eventuale sottostringa dispositivo preferito
PBX_OUTBOUND_DEVICE_FALLBACK_MS   grace period per dispositivo (default 3000)
```

### 4.7 Carico verso il PBX (profilo attuale)

| Operazione | Cadenza | Note |
|---|---|---|
| XAPI `ActiveCalls` | 1 richiesta/s **solo** mentre almeno una chiamata è tracciata; 0 quando inattivo | Snapshot condiviso tra tutti i tracker; refresh immediato su evento Call Control |
| XAPI `ReportCallLogData` | Ogni 2 minuti, fino a 40 pagine × 500 righe | Backfill iniziale 24 h |
| Lista dispositivi + `makecall` | Per chiamata in uscita | Basso |
| `PATCH Users QueueStatus` | Solo su pausa/ripresa | Basso |
| Call Control WebSocket | Connessione persistente | Una sola connessione attiva |

### 4.8 Real-time verso l'operatore

Canale WebSocket `/ws` per operatore. Messaggi principali: `hello`, `me`, `telephony-status`, `incoming-call`, `call-waiting`/`call-waiting-closed`, `outbound-call`, `call-state`, `call-ended`, `call-dismissed`, `call-case-linked`, `routing-alert`, `operator-prompt`/`operator-prompt-closed`.

Alla riconnessione il backend reinvia chiamate in ingresso pendenti, notifiche di attesa, prompt e chiamata in uscita corrente.
