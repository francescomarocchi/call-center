# MyCarSafe Call Center — operator flow wireframe

Reference extract of Figma file `Q6BRESqKeMmAYf1HqFdpJs` (node `0:1`).  
**Extracted:** 2026-11-25. **This is not the approved specification.** It is a low-fidelity wireframe with fictional data,
kept as an implementation reference. Copy is quoted from the file; markers such as
“proposta digit” and “Da confermare” are preserved. A few sentences are truncated in Figma itself (layer names).

---

## 1. Vocabulary

| Concept | Question it answers | Frequency | Values |
| --- | --- | --- | --- |
| **Riepilogo chiamata** | What happened in this call? | Every call | Decisione presa · Ricontatto concordato · Non raggiunto |
| **Esito pratica** | How did the case end? | Once per case, definitive | Canalizzato · Non canalizzato · Non canalizzabile |
| **Stato sinistro** | Is the claim open? | Once, when the claim opens | Non aperto · Aperto (with claim number) |
| **Stato** | Where is the case now? | Changes as the case progresses | Nuovo contatto · Da richiamare · Canalizzato · Non canalizzato · Non canalizzabile |

`Riepilogo chiamata` is per call. `Esito pratica` is per case and final.
`Canalizzato` has two sub-states: **In attesa sinistro** until the claim number is saved, then **Sinistro aperto**.
Customer and workshop messages only start at **Sinistro aperto**.

---

## 2. State machine (as described by the wireframe)

```text
Nuovo contatto
  ├─ call answered, decision taken ──────────────► Esito pratica
  ├─ call answered, wants a callback ───────────► Da richiamare (callback date/time)
  └─ not reached (no answer/busy/wrong number) ─► Da richiamare (attempts n of max)

Esito pratica (definitive, once per case):
  Canalizzato
     ├─ claim not open yet ─────────────────────► stato Canalizzato · In attesa sinistro
     └─ claim number saved (A8) ────────────────► stato Canalizzato · Sinistro aperto
  Non canalizzato    (customer refused the workshop; substate mandatory)
  Non canalizzabile  (claim type not eligible; substate mandatory)
```

Rules attached to the machine:

- Every call must end with a **Riepilogo chiamata** before the operator receives new calls *(proposta digit)*.
- `Ricontatto concordato` is **not** an outcome: the case stays open and returns to the top of the queue at the agreed time.
- `Non canalizzato` / `Non canalizzabile` are final: level 1 closes the case; level 2 returns it to the company.
- The case in MyCarSafe is created only when the claim number is saved (A8).
- No customer SMS or workshop email is sent before the claim is open.

---

## 3. Flow map

---

## 4. Shared chrome and rails

These blocks are component instances reused by every screen, documented once here.

**Portale host** — `MyCarSafe` · *Portale esistente: navigazione da riprendere dal design attuale* · `Manuali` (tag Fase 2) · `Operatore fittizio`.

**Barra telefonica** — `● Disponibile` · `Pausa` · `Nessuna chiamata in corso` · `Telefono connesso`.

**Contesto pratica** (left rail)

- Cliente: name, phone, address, `Aggiungi un altro numero`.
- Badge: `○ Sinistro non aperto · Livello 1` / `● SN-… · Livello 2`.
- Company, claim number, claim type, plate, state, final outcome.
- `STORICO CHIAMATE · n DI 5 TENTATIVI` with direction (`↗ Uscita`, `↙ Entrata`) and outcome.
- `DOCUMENTI` with attachment count.

**Leve e diario** (right rail)

- `LEVE COMMERCIALI`: commercial levers (e.g. Franchigia dimezzata, Auto di cortesia gratuita, RFS).
- `DIARIO PRATICA`: `Nota interna` / `Nota esterna`; internal notes are visible only to the call center.
- Note composer and note list, each labelled `Interna` or `Esterna` with author/time.

---

## 5. Flusso operatore

### A1 · Coda di lavoro

**Scopo.** L'operatore non sceglie: preme Prossimo incarico e il sistema apre la pratica con priorità più alta tra quelle assegnabili a lui.

**Elementi visibili.**

- Coda di lavoro
- 14 pratiche assegnabili
- Cerca per nome, numero sinistro, compagnia, targa
- ◆ Ricontatto concordato alle 11:30
- Luca Neri (fittizio) · sale in testa alla coda all'orario concordato
- ◇ Mio ricontatto alle 16:00
- Sara Gallo (fittizia) · impostato da te dopo una mancata risposta
- Tutte
- Sinistro non aperto
- Sinistro aperto
- Da richiamare
- In attesa sinistro
- Priorità
- Cliente
- Compagnia
- Sinistro
- Stato
- Tentativi
- Carrozzeria
- Scadenza
- In lavorazione
- ▲
- Alta
- Mario Bianchi (fittizio)
- Compagnia Demo
- ○ Non aperto
- Livello 1
- 2 di 5
- 4 km
- Oggi 17:00
- Anna Rossi (fittizia)
- ● SN-000118
- Livello 2
- 1 di 5
- Oggi 18:00
- Paolo Verdi (fittizio)
- Compagnia Test
- Nuovo contatto
- 0 di 5
- 7 km
- Domani
- Bloccata: Giulia B.
- ■
- Media
- Sara Gallo (fittizia)
- 9 km
- Luigi Conti (fittizio)
- ● SN-000097
- 3 di 5
- Elena Riva (fittizia)
- 12 km
- Tra 2 giorni
- ●
- Bassa
- Marco Testa (fittizio)
- 14 km
- Tra 3 giorni

**Dati di esempio.**

- Riga 1: ▲ · Alta · Mario Bianchi (fittizio) · Compagnia Demo · ○ Non aperto · Livello 1 · Da richiamare · 2 di 5 · 4 km · Oggi 17:00
- Riga 2: ▲ · Alta · Anna Rossi (fittizia) · Compagnia Demo · ● SN-000118 · Livello 2 · Da richiamare · 1 di 5 · 4 km · Oggi 18:00
- Riga 3: ▲ · Alta · Paolo Verdi (fittizio) · Compagnia Test · ○ Non aperto · Livello 1 · Nuovo contatto · 0 di 5 · 7 km · Domani · Bloccata: Giulia B.
- Riga 4: ■ · Media · Sara Gallo (fittizia) · Compagnia Test · ○ Non aperto · Livello 1 · Da richiamare · 1 di 5 · 9 km · Domani
- Riga 5: ■ · Media · Luigi Conti (fittizio) · Compagnia Demo · ● SN-000097 · Livello 2 · Da richiamare · 3 di 5 · 9 km · Domani
- Riga 6: ■ · Media · Elena Riva (fittizia) · Compagnia Test · ○ Non aperto · Livello 1 · Da richiamare · 1 di 5 · 12 km · Tra 2 giorni
- Riga 7: ● · Bassa · Marco Testa (fittizio) · Compagnia Demo · ○ Non aperto · Livello 1 · Nuovo contatto · 0 di 5 · 14 km · Tra 3 giorni

**Regole e note.**

- Il pulsante Prossimo incarico apre la pratica più urgente, così l'operatore non sceglie dalla lista.  
  *Fonte: Backlog E3.3*
- Il backend calcola l'ordine della coda.  
  *Fonte: Backlog E3.1*
- Un ricontatto concordato con il cliente sale in testa alla coda all'orario concordato.  
  *Fonte: Backlog E3.6*
- Il mio ricontatto è un orario che l'operatore ha fissato per sé. Lo vede solo quell'operatore.  
  *Fonte: Capitolato §9.1. Mostrarlo qui: proposta digit.*
- La ricerca trova una pratica per nome del cliente, numero di sinistro, compagnia o targa. I risultati seguono gli stessi filtri della lista.  
  *Fonte: proposta digit dopo l'incontro di allineamento con A21. Non presente nei documenti.*
- Gli operatori vedono e cercano solo le pratiche delle compagnie a cui sono assegnati. Possono aprire ciò che trovano. Il blocco della pratica vale comunque.  
  *Fonte: allineamento del 9 novembre 2026.*

### A2 · Anteprima pratica

**Scopo.** L'operatore vede la pratica prima di chiamare. Mentre è aperta, nessun altro operatore può lavorarci.

**Elementi visibili.**

- Chiama Mario Bianchi
- In uscita dal numero dedicato di Compagnia Demo
- RIEPILOGO PRATICA
- Priorità alta · Scade oggi alle 17:00 · Carrozzeria Carsafe a 4 km
- ATTIVITÀ RECENTE
- Ultimo tentativo: ieri alle 16:40, occupato
- SMS di tentato contatto inviato ieri alle 16:41

**Regole e note.**

- Le colonne laterali restano uguali quando parte la chiamata. Cambia solo il centro.  
  *Fonte: il Backlog E5 chiede tutto in un'unica vista. Le tre colonne: proposta digit.*
- Gli altri operatori vedono chi sta lavorando su una pratica e non possono lavorarci.  
  *Fonte: Backlog E5.2*
- La chiamata passa dal backend, così è collegata alla pratica fin dall'inizio.  
  *Fonte: Backlog E4.3*
- 5 tentativi è un esempio inventato. I documenti chiedono un massimo ma non danno un numero.  
  *Fonte: Backlog E3.5*
- Lo storico chiamate mostra le chiamate in entrata e in uscita della pratica. Le frecce e le parole Entrata e Uscita indicano la direzione.  
  *Fonte: Backlog E4.7 ed E5.1. Indicatori di direzione: proposta digit.*
- Una pratica di primo livello ha già il tipo di sinistro, ma non il numero. Il tipo arriva con l'incarico della compagnia. Il numero arriva all'apertura del sinistro.  
  *Fonte: nostra lettura del Capitolato §2.3, §3.3, §7.1 e §12.1. Scarti all'import, code e script usano tutti il tipo prima dell'apertura del sinistro. RCA è un esempio.*
- L'SMS di preavviso chiamata è automatico. Lo invia il backend, non l'operatore.  
  *Fonte: allineamento del 9 novembre 2026. Capitolato §8.1, Backlog E9.3.*
- Le chiamate passate in cui qualcuno ha parlato hanno un link alla schermata 6.  
  *Fonte: collegamento tra schermate.*
- Aggiungi un altro numero apre la schermata 7.  
  *Fonte: collegamento tra schermate.*
- **Da confermare** — I documenti non dicono quando inizia il blocco. Proponiamo all'apertura della pratica, fino a Torna alla coda.  
  *Fonte: proposta digit, non presente nei documenti.*
- **Da confermare** — Ogni file di import riporta il tipo di sinistro? Una pratica di secondo livello arriva sempre con il numero di sinistro?  
  *Fonte: piano di progetto, formati di import attesi da A21 entro il 13 novembre. Il Backlog E2.9 indica il numero di sinistro come possibile chiave di abbinamento.*

### A5 · In chiamata: dati sinistro

**Scopo.** Il cliente ha accettato carrozzeria e data, quindi ora l'operatore raccoglie i dati per aprire il sinistro.

**Elementi visibili.**

- ✓
- Carrozzeria
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- ✓ Saluto
- ✓ Proposta
- Chiusura
- SCRIPT
- Qui compare il testo dello script per questa fase.
- DATI DI APERTURA SINISTRO
- Data sinistro
- 12/10/2026
- Luogo
- Torino
- Cosa è successo
- —
- Interlocutore
- Veicolo marciante
- Sì
- Telefono di contatto
- +39 333 000 0000

**Regole e note.**

- Lo script ha quattro fasi: saluto, proposta, dati sinistro, chiusura. Cambia per compagnia e tipo di sinistro.  
  *Fonte: Capitolato §12.1 e Backlog E5.5 per le fasi. La proposta per prima: proposta digit.*
- Nel recall di secondo livello il sinistro è già aperto, quindi non c'è il passo dei dati sinistro.  
  *Fonte: Capitolato §3.2 e Backlog E6.5 descrivono il recall. Nascondere il modulo: proposta digit.*
- La registrazione compare solo per le compagnie che la consentono.  
  *Fonte: Backlog E1.4 ed E4.8, Capitolato §13.1*
- Il trasferimento è nella schermata 5.  
  *Fonte: collegamento tra schermate.*
- Non interessato porta alla schermata 2 e Richiamare più tardi alla schermata 3. Nessun appuntamento viene prenotato.  
  *Fonte: scelta di progetto digit. Collegamento tra schermate.*

### A3 · In chiamata: proposta carrozzeria

**Scopo.** La mappa si apre con la chiamata, così l'operatore vede cosa proporre. Lo script resta sopra, cliente e leve restano visibili.

**Elementi visibili.**

- 1
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- ✓ Saluto
- Proposta
- Chiusura
- SCRIPT
- Qui compare il testo dello script per questa fase.
- Manuale di questa pratica
- FASE 2
- Via Esempio 1, Torino
- da anagrafica cliente
- Mappa
- Cliente e carrozzerie:
- segnaposto numerati, non solo colore
- RETE CARSAFE · PER DISTANZA STRADALE
- Carrozzeria Uno
- 4,2 km · 12 min
- 8 pratiche aperte
- Carrozzeria Due
- 6,8 km · 18 min
- 3 pratiche aperte
- Carrozzeria Tre
- 9,1 km · 21 min
- 15 pratiche aperte
- Carrozzeria Quattro
- 11,4 km · 26 min
- 5 pratiche aperte
- Invia elenco al cliente

**Regole e note.**

- La mappa si apre all'inizio della chiamata, così l'operatore vede subito cosa proporre.  
  *Fonte: proposta digit. Il Capitolato §3.1 mette la canalizzazione prima della raccolta dati.*
- Lo script resta sopra la mappa, perché l'operatore lo legge durante la chiamata.  
  *Fonte: Capitolato §12 e Backlog E5.5. La posizione: proposta digit.*
- La mappa parte dall'indirizzo del cliente. Mostra solo le carrozzerie attive che lavorano con questa compagnia, prima le più vicine su strada.  
  *Fonte: Capitolato §5.1, §5.2 e §5.3, Backlog E7.1 ed E7.3*
- Altro indirizzo aggiorna la lista ma non cambia l'indirizzo salvato del cliente.  
  *Fonte: Capitolato §5.1 e Backlog E7.2*
- Il carico di lavoro è mostrato perché l'operatore possa proporre una carrozzeria meno impegnata.  
  *Fonte: Capitolato §5.6 e Backlog E7.4*
- Non interessato porta alla schermata 2. Richiamare più tardi porta alla schermata 3.  
  *Fonte: collegamento tra schermate.*
- Carico di lavoro e sospensione restano nel pilota. Il perimetro del pilota si conferma con A21 a fine POC.  
  *Fonte: incontro di allineamento con A21. Perimetro del pilota da confermare a fine POC.*
- Il pilota usa solo la rete Carsafe. Le carrozzerie dirette della compagnia arrivano nella fase 2.  
  *Fonte: incontro di allineamento con A21, Backlog E7.7 ed E7.8*
- Primo slot libero e valutazione della carrozzeria non sono mostrati perché arrivano nella fase 2.  
  *Fonte: Backlog E7.9 ed E7.6*
- Fase 2, in viola: Manuali (intestazione) e Manuale di questa  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026. Capitolat*

### A4 · In chiamata: appuntamento

**Scopo.** L'operatore sceglie uno slot mentre concorda la data al telefono. Le disponibilità sono quelle definite dalla carrozzeria nel portale.

**Elementi visibili.**

- ✓
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- Carrozzeria Uno
- Via Prova 10, Torino · 4,2 km · 12 min
- PRESA VISIONE · SETTIMANA DEL 9 NOVEMBRE
- Lun 9
- 10:00-11:00
- 16:00-17:00
- Mar 10
- Mer 11
- 9:00-10:00
- 11:00-12:00
- Gio 12
- Ven 13
- Grigio: slot già occupato
- SLOT SCELTO
- Martedì 10 novembre, 10:00-11:00
- L'appuntamento si prenota al salvataggio della chiamata.

**Regole e note.**

- Carrozzeria e data vengono prima, così l'operatore non compila mai i dati sinistro per un cliente senza una carrozzeria adatta.  
  *Fonte: scelta di progetto digit. Capitolato §9.2 e Backlog E8.3 per la prenotazione.*
- Ogni carrozzeria definisce i propri slot disponibili.  
  *Fonte: Capitolato §9.2, Backlog E8.1 ed E8.2*
- L'operatore sceglie lo slot durante la chiamata. La carrozzeria riceve l'email solo all'apertura del sinistro (A8, A9).  
  *Fonte: Capitolato §9.2, Backlog E8.3 e E8.4. .*
- Non interessato porta alla schermata 2 e Richiamare più tardi alla schermata 3.  
  *Fonte: Collegamento tra schermate.*
- Spostare o annullare un appuntamento non è nel pilota.  
  *Fonte: Backlog E8.6 (fase 2)*
- Gli appuntamenti restano nel pilota.  
  *Fonte: incontro di allineamento con A21.*

### A6 · Chiudi chiamata: Canalizzato - In attesa sinistro

**Scopo.** La chiamata ha un riepilogo. La pratica è Canalizzata, con sottostato In attesa sinistro. L'appuntamento è prenotato, ma la carrozzeria lo viene a sapere solo all'apertura del sinistro.

**Elementi visibili.**

- ✓
- Carrozzeria
- Appuntamento
- Dati sinistro
- 4
- Chiudi chiamata
- RIEPILOGO CHIAMATA · UNO PER OGNI CHIAMATA
- ◉
- Decisione presa
- Cliente raggiunto, la pratica può chiudersi qui
- ○
- Ricontatto concordato
- Il cliente vuole essere richiamato
- Non raggiunto
- Nessuna risposta, occupato o numero errato
- ESITO PRATICA · UNO PER PRATICA, DEFINITIVO
- Canalizzato /In attesa sinistro
- Il sottostato passa a Sinistro aperto all'apertura del sinistro
- Non canalizzato
- Il cliente ha rifiutato la carrozzeria. Chiede il sottostato
- Non canalizzabile
- Tipo sinistro non idoneo. Chiede il sottostato
- APPUNTAMENTO
- Carrozzeria Uno · martedì 10 novembre, 10:00-11:00
- AZIONI AUTOMATICHE DOPO IL SALVATAGGIO
- Prenota l'appuntamento. La carrozzeria non riceve ancora l'email
- Genera l'email di apertura sinistro con documenti e carrozzeria
- Imposta lo stato Canalizzato, sottostato In attesa sinistro
- Aggiunge la pratica alla lista In attesa sinistro

**Regole e note.**

- Riepilogo chiamata ed esito pratica sono separati. Ogni chiamata ha un riepilogo. La pratica ha un solo esito definitivo.  
  *Fonte: incontro di allineamento con A21.*
- La pratica diventa Canalizzata, con sottostato In attesa sinistro. Passa a Sinistro aperto quando si salva il numero di sinistro.  
  *Fonte: allineamento del 9 novembre 2026.*
- L'operatore deve salvare un riepilogo chiamata prima di ricevere nuove chiamate.  
  *Fonte: proposta digit, non presente nei documenti.*
- Dopo il salvataggio parte l'email per il sinistro e il sottostato è In attesa sinistro.  
  *Fonte: Capitolato §3.3 e Backlog E6.3*
- Nessun SMS al cliente e nessuna email alla carrozzeria finché il sinistro non è aperto. L'operatore dice al cliente che riceverà un'email o un SMS quando la richiesta sarà completa.  
  *Fonte: allineamento del 9 novembre 2026. Le parole esatte vanno nello script della compagnia.*
- Un cliente indeciso va in Ricontatto concordato. Il sinistro non viene ancora aperto.  
  *Fonte: proposta digit, non presente nei documenti.*
- La pratica non è ancora creata in MyCarSafe. Succede all'apertura del sinistro, nella schermata A8.  
  *Fonte: Backlog E2.8*
- Non canalizzato è nella schermata 2. Il ricontatto è nella schermata 3. Cliente non raggiunto è nella schermata 1.  
  *Fonte: collegamento tra schermate.*
- **Da confermare** — L'appuntamento si prenota al salvataggio, ma la carrozzeria lo viene a sapere solo all'apertura del sinistro. Cosa succede se la data passa prima?  
  *Fonte: Capitolato §3.1 e §9.2*

### 2 · Chiudi chiamata: Non canalizzato

**Scopo.** Il cliente ha rifiutato o il sinistro non è idoneo. Entrambi sono esiti definitivi e l'operatore deve scegliere un sottostato.

**Elementi visibili.**

- ✓
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- RIEPILOGO CHIAMATA · UNO PER OGNI CHIAMATA
- ◉
- Decisione presa
- Cliente raggiunto, la pratica può chiudersi qui
- ○
- Ricontatto concordato
- Il cliente vuole essere richiamato
- Non raggiunto
- Nessuna risposta, occupato o numero errato
- ESITO PRATICA · UNO PER PRATICA, DEFINITIVO
- Canalizzato · In attesa sinistro
- Il sottostato passa a Sinistro aperto all'apertura del sinistro
- Non canalizzato
- Il cliente ha rifiutato la carrozzeria
- Non canalizzabile
- Tipo sinistro non idoneo
- Sottostato (obbligatorio)
- Scegli un sottostato…
- Sottostato esistente A
- Sottostato esistente B
- Sottostato esistente C
- AZIONI AUTOMATICHE DOPO IL SALVATAGGIO
- Chiude la pratica
- Non parte nessuna email per il sinistro

**Regole e note.**

- Non canalizzato significa che il cliente ha rifiutato. Non canalizzabile significa che il tipo di sinistro non è idoneo.  
  *Fonte: incontro di allineamento con A21.*
- Entrambi gli esiti sono definitivi. Un cliente che rifiuta non dà i dati del sinistro, quindi la chiamata finisce qui.  
  *Fonte: proposta digit.*
- Livello 1, sinistro non aperto: la pratica si chiude. Non si apre nessun sinistro e non si crea nulla in MyCarSafe. Livello 2, sinistro aperto: la pratica torna alla compagnia.  
  *Fonte: allineamento del 9 novembre 2026. Modifica il Capitolato §3.3 e §8.1.*
- Nella schermata B5 la prima scheda è Canalizzato, perché il sinistro è aperto.  
  *Fonte: collegamento tra schermate.*
- **Da confermare** — Livello 1: quando la pratica si chiude senza sinistro, la compagnia riceve comunque l'esito? Quale sottostato prende la pratica?  
  *Fonte: Backlog E10.2. Allineamento del 9 novembre 2026.*
- **Da confermare** — Quali sono i sottostati attuali? Nessun documento li elenca, quindi questi sono segnaposto. Possiamo riprenderli dal portale esistente.  
  *Fonte: Capitolato §8.2*

### 3 · Chiudi chiamata: ricontatto concordato

**Scopo.** L'operatore imposta data, ora e note quando il cliente chiede di essere richiamato. Si apre da Ricontatto concordato nel riepilogo chiamata.

**Elementi visibili.**

- ✓
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- RIEPILOGO CHIAMATA · UNO PER OGNI CHIAMATA
- ○
- Decisione presa
- Cliente raggiunto, la pratica può chiudersi qui
- ◉
- Ricontatto concordato
- Il cliente vuole essere richiamato
- Non raggiunto
- Nessuna risposta, occupato o numero errato
- Data
- Mer 4 novembre
- Ora
- 16:30
- Note
- Scrivi cosa hai concordato con il cliente…
- ESITO PRATICA
- Nessuno. La pratica resta aperta.
- DOPO IL SALVATAGGIO
- La pratica torna in testa alla coda a quest'ora
- Ricevi un popup di promemoria prima del ricontatto
- Invia al cliente un SMS con data e ora concordate

**Regole e note.**

- Il ricontatto è un riepilogo chiamata, non un esito, quindi la pratica resta aperta.  
  *Fonte: incontro di allineamento con A21.*
- Il modulo ha data, ora e note.  
  *Fonte: Backlog E6.9, Capitolato §9.1*
- All'orario concordato la pratica prende la priorità massima e un popup avvisa prima l'operatore.  
  *Fonte: Backlog E3.6 ed E6.10, Capitolato §9.1*
- Il cliente riceve un SMS con data e ora concordate.  
  *Fonte: allineamento del 9 novembre 2026. Il Capitolato §10.1 non prevede questo messaggio, serve una storia nel backlog.*
- Il calendario personale dell'operatore non è nel pilota.  
  *Fonte: Backlog E6.11 (fase 2)*

### A8 · Inserisci il numero di sinistro

**Scopo.** All'apertura del sinistro l'operatore ne inserisce il numero. Il sottostato passa a Sinistro aperto.

**Elementi visibili.**

- Inserisci il numero di sinistro
- Email di apertura sinistro inviata il 03/11 alle 11:45
- Numero sinistro
- SN-000123
- AZIONI AUTOMATICHE DOPO IL SALVATAGGIO
- Crea la pratica in MyCarSafe, collegata a questa pratica call center
- Il sottostato passa a Sinistro aperto e la pratica va alla carrozzeria
- Invia un SMS al cliente e un'email alla carrozzeria, con la data della presa visione

**Regole e note.**

- L'operatore registra a mano il numero quando lo riceve dalla compagnia.  
  *Fonte: Backlog E6.4, Capitolato §3.3*
- Il salvataggio crea la pratica in MyCarSafe. La schermata A9 mostra il link.  
  *Fonte: Backlog E2.8*
- Il salvataggio porta il sottostato a Sinistro aperto. La pratica è già Canalizzata.  
  *Fonte: allineamento del 9 novembre 2026.*
- La lettura automatica del numero dalla risposta della compagnia arriva nella fase 2.  
  *Fonte: Backlog E10.4 (fase 2)*
- **Da confermare** — Non è ancora deciso come si recupera il numero. (La compagnia risponde via email, o qualcuno deve chiamare o controllare un portale? Se dopo qualche giorno non arriva risposta, chi sollecita la compagnia?)  
  *Fonte: nota al Capitolato §3.3, punti aperti del Backlog*

### A7 · Lista In attesa sinistro

**Scopo.** L'operatore ha concluso queste pratiche, ma il sinistro non è ancora aperto.

**Elementi visibili.**

- In attesa sinistro
- 6 pratiche
- Cerca per nome, numero sinistro, compagnia, targa
- ◆ Ricontatto concordato alle 11:30
- Luca Neri (fittizio) · sale in testa alla coda all'orario concordato
- Tutte
- Sinistro non aperto
- Sinistro aperto
- Da richiamare
- In attesa
- Cliente
- Compagnia
- Tipo sinistro
- Carrozzeria
- Email
- Presa visione
- Esito pratica
- Azione
- ▲
- 1 giorno
- Mario Bianchi (fittizio)
- Compagnia Demo
- RCA
- Carrozzeria Uno
- 03/11
- 10/11
- Ancora nessuno
- Inserisci numero
- Carla Monti (fittizia)
- Compagnia Test
- Carrozzeria Due
- 12/11
- 2 giorni
- Bruno Leone (fittizio)
- 02/11
- ■
- Silvia Ricci (fittizia)
- Carrozzeria Tre
- 11/11
- 3 giorni
- Franco Villa (fittizio)
- 30/10
- 13/11
- 4 giorni
- Rita Serra (fittizia)
- 29/10
- 09/11
- ●
- Bassa
- Marco Testa (fittizio)
- Recall di primo livello
- Nuovo contatto
- 0 di 5
- 14 km
- Tra 3 giorni

**Dati di esempio.**

- Riga 1: ▲ · 1 giorno · Mario Bianchi (fittizio) · Compagnia Demo · RCA · Carrozzeria Uno · 03/11 · 10/11 · Ancora nessuno · Inserisci numero
- Riga 2: ▲ · 1 giorno · Carla Monti (fittizia) · Compagnia Test · RCA · Carrozzeria Due · 03/11 · 12/11 · Ancora nessuno · Inserisci numero
- Riga 3: ▲ · 2 giorni · Bruno Leone (fittizio) · Compagnia Test · RCA · Carrozzeria Due · 02/11 · 12/11 · Ancora nessuno · Inserisci numero
- Riga 4: ■ · 2 giorni · Silvia Ricci (fittizia) · Compagnia Demo · RCA · Carrozzeria Tre · 02/11 · 11/11 · Ancora nessuno · Inserisci numero
- Riga 5: ■ · 3 giorni · Franco Villa (fittizio) · Compagnia Test · RCA · Carrozzeria Tre · 30/10 · 13/11 · Ancora nessuno · Inserisci numero
- Riga 6: ■ · 4 giorni · Rita Serra (fittizia) · Compagnia Demo · RCA · Carrozzeria Uno · 29/10 · 09/11 · Ancora nessuno · Inserisci numero
- Riga 7: ● · Bassa · Marco Testa (fittizio) · Compagnia Demo · Recall di primo livello · Nuovo contatto · 0 di 5 · 14 km · Tra 3 giorni

**Regole e note.**

- Le pratiche compaiono qui dopo l'invio dell'email per il sinistro. Gli operatori aprono la lista dal filtro In attesa sinistro nella coda di lavoro.  
  *Fonte: idea dall'incontro di allineamento con A21. Il Capitolato §7.2 elenca l'apertura sinistro tra le attività.*
- La pratica esce dalla lista quando si salva il numero di sinistro e il sottostato passa a Sinistro aperto, oppure quando viene abbinato l'incarico ufficiale della compagnia.  
  *Fonte: Capitolato §3.3 e §8.1, Backlog E2.9*
- Inserisci numero apre la schermata A8.  
  *Fonte: collegamento tra schermate.*
- **Da confermare** — Chi apre il sinistro: la compagnia o l'operatore? Se è la compagnia, questa lista serve solo a seguire le pratiche. Se è l'operatore, è una lista di lavoro.  
  *Fonte: incontro di allineamento con A21, nota al Capitolato §3.3*
- **Da confermare** — Tutti gli operatori vedono questa lista. Si intendono tutti gli operatori della compagnia della pratica? Gli operatori vedono solo le pratiche delle proprie compagnie.  
  *Fonte: allineamento del 9 novembre 2026.*

### B1 · Coda di lavoro

**Scopo.** Stessa schermata di A1. Su queste pratiche il sinistro esiste già.

**Elementi visibili.**

- Coda di lavoro
- 14 pratiche assegnabili
- Cerca per nome, numero sinistro, compagnia, targa
- ◆ Ricontatto concordato alle 11:30
- Luca Neri (fittizio) · sale in testa alla coda all'orario concordato
- Tutte
- Sinistro non aperto
- Sinistro aperto
- Da richiamare
- In attesa sinistro
- Priorità
- Cliente
- Compagnia
- Sinistro
- Stato
- Tentativi
- Carrozzeria
- Scadenza
- In lavorazione
- ▲
- Alta
- Anna Rossi (fittizia)
- Compagnia Demo
- ● SN-000118
- Livello 2
- 1 di 5
- 4 km
- Oggi 18:00
- Teresa Moro (fittizia)
- ● SN-000124
- 6 km
- Davide Fontana (fittizio)
- Compagnia Test
- ● SN-000131
- Nuovo contatto
- 0 di 5
- 7 km
- Domani
- Bloccata: Giulia B.
- ■
- Media
- Irene Costa (fittizia)
- ● SN-000126
- 9 km
- Luigi Conti (fittizio)
- ● SN-000097
- 3 di 5
- Piero Greco (fittizio)
- ● SN-000109
- 12 km
- Tra 2 giorni
- ●
- Bassa
- Nadia Ferri (fittizia)
- ● SN-000104
- 14 km
- Tra 3 giorni

**Dati di esempio.**

- Riga 1: ▲ · Alta · Anna Rossi (fittizia) · Compagnia Demo · ● SN-000118 · Livello 2 · Da richiamare · 1 di 5 · 4 km · Oggi 18:00
- Riga 2: ▲ · Alta · Teresa Moro (fittizia) · Compagnia Demo · ● SN-000124 · Livello 2 · Da richiamare · 1 di 5 · 6 km · Oggi 18:00
- Riga 3: ▲ · Alta · Davide Fontana (fittizio) · Compagnia Test · ● SN-000131 · Livello 2 · Nuovo contatto · 0 di 5 · 7 km · Domani · Bloccata: Giulia B.
- Riga 4: ■ · Media · Irene Costa (fittizia) · Compagnia Test · ● SN-000126 · Livello 2 · Nuovo contatto · 0 di 5 · 9 km · Domani
- Riga 5: ■ · Media · Luigi Conti (fittizio) · Compagnia Demo · ● SN-000097 · Livello 2 · Da richiamare · 3 di 5 · 9 km · Domani
- Riga 6: ■ · Media · Piero Greco (fittizio) · Compagnia Test · ● SN-000109 · Livello 2 · Da richiamare · 1 di 5 · 12 km · Tra 2 giorni
- Riga 7: ● · Bassa · Nadia Ferri (fittizia) · Compagnia Demo · ● SN-000104 · Livello 2 · Nuovo contatto · 0 di 5 · 14 km · Tra 3 giorni

**Regole e note.**

- Il filtro Sinistro aperto è attivo. Ricerca e tutte le altre note sono sulla schermata A1.  
  *Fonte: incontro di allineamento con A21.*

### B2 · Anteprima pratica

**Scopo.** Stessa schermata di A2, con il numero di sinistro nella colonna della pratica.

**Elementi visibili.**

- Chiama Anna Rossi
- In uscita dal numero dedicato di Compagnia Demo
- RIEPILOGO PRATICA
- Priorità alta · Scade oggi alle 18:00 · Carrozzeria Carsafe a 4 km
- ATTIVITÀ RECENTE
- Sinistro aperto il 30/10
- Ultimo tentativo: ieri alle 16:40, nessuna risposta

**Regole e note.**

- La colonna della pratica mostra il numero di sinistro, che resta visibile durante la chiamata. Tutte le altre note sono sulla schermata A2.  
  *Fonte: incontro di allineamento con A21. Posizione nella colonna della pratica: proposta digit. Il numero è un esempio inventato.*

### B3 · In chiamata: proposta carrozzeria

**Scopo.** Stessa schermata di A3. Il sinistro è già aperto, quindi non servono i dati sinistro.

**Elementi visibili.**

- ✓ Saluto
- Proposta
- Chiusura
- SCRIPT
- Qui compare il testo dello script per questa fase.
- Manuale di questa pratica
- FASE 2
- Via Esempio 2, Torino
- da anagrafica cliente
- Mappa
- Cliente e carrozzerie:
- segnaposto numerati, non solo colore
- RETE CARSAFE · PER DISTANZA STRADALE
- Carrozzeria Uno
- 4,2 km · 12 min
- 8 pratiche aperte
- Carrozzeria Due
- 6,8 km · 18 min
- 3 pratiche aperte
- Carrozzeria Tre
- 9,1 km · 21 min
- 15 pratiche aperte
- Carrozzeria Quattro
- 11,4 km · 26 min
- 5 pratiche aperte
- Invia elenco al cliente

**Regole e note.**

- Stessa schermata di A3. Note e domande aperte sono lì.  
  *Fonte: collegamento tra schermate.*
- Fase 2, in viola: Manuali (intestazione) e Manuale di questa  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026. Capitolat*

### B4 · In chiamata: appuntamento

**Scopo.** Stessa schermata di A4.

**Elementi visibili.**

- Carrozzeria Uno
- Via Prova 10, Torino · 4,2 km · 12 min
- PRESA VISIONE · SETTIMANA DEL 9 NOVEMBRE
- Lun 9
- 10:00-11:00
- 16:00-17:00
- Mar 10
- Mer 11
- 9:00-10:00
- 11:00-12:00
- Gio 12
- Ven 13
- Grigio: slot già occupato
- SLOT SCELTO
- Martedì 10 novembre, 10:00-11:00
- L'appuntamento si prenota al salvataggio della chiamata.

**Regole e note.**

- Stessa schermata di A4. Note e domande aperte sono lì.  
  *Fonte: collegamento tra schermate.*

### B5 · Chiudi chiamata: Canalizzato

**Scopo.** Il sinistro è aperto, quindi l'operatore può impostare l'esito pratica a Canalizzato.

**Elementi visibili.**

- RIEPILOGO CHIAMATA · UNO PER OGNI CHIAMATA
- ◉
- Decisione presa
- Cliente raggiunto, la pratica può chiudersi qui
- ○
- Ricontatto concordato
- Il cliente vuole essere richiamato
- Non raggiunto
- Nessuna risposta, occupato o numero errato
- ESITO PRATICA · UNO PER PRATICA, DEFINITIVO
- Canalizzato
- Il sinistro è aperto e il cliente accetta la carrozzeria
- Non canalizzato
- Il cliente ha rifiutato la carrozzeria. Chiede il sottostato
- Non canalizzabile
- Tipo sinistro non idoneo. Chiede il sottostato
- CARROZZERIA
- Carrozzeria Uno · martedì 10 novembre, 10:00-11:00
- AZIONI AUTOMATICHE DOPO IL SALVATAGGIO
- Prenota l'appuntamento e invia l'email alla carrozzeria
- Crea o aggiorna la pratica in MyCarSafe
- Invia al cliente un SMS con i contatti e la data della presa visione
- Porta la pratica in "Da accettare" e la invia alla carrozzeria

**Regole e note.**

- Canalizzato è disponibile perché il sinistro è aperto.  
  *Fonte: incontro di allineamento con A21.*
- Il salvataggio crea o aggiorna la pratica in MyCarSafe. La schermata B6 mostra il link.  
  *Fonte: Backlog E2.8*
- L'esito pratica resta sempre sulla pratica ed è separato dal suo stato.  
  *Fonte: Capitolato §8.2 e Backlog E6.7*
- Dopo il salvataggio parte l'SMS e la pratica arriva alla carrozzeria.  
  *Fonte: Capitolato §8.1 e Backlog E9.5*
- Non canalizzato è nella schermata 2. Il ricontatto è nella schermata 3. Cliente non raggiunto è nella schermata 1.  
  *Fonte: collegamento tra schermate.*

### 1 · Chiudi chiamata: cliente non raggiunto

**Scopo.** Il cliente non ha risposto, quindi la chiamata ha un riepilogo e la pratica resta aperta. L'operatore può fissare un proprio ricontatto.

**Elementi visibili.**

- 1
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- RIEPILOGO CHIAMATA · UNO PER OGNI CHIAMATA
- ○
- Decisione presa
- Cliente raggiunto, la pratica può chiudersi qui
- Ricontatto concordato
- Il cliente vuole essere richiamato
- ◉
- Non raggiunto
- Nessuna risposta, occupato o numero errato
- Motivo (obbligatorio)
- Nessuna risposta
- Occupato
- Numero errato
- Titolo ricontatto
- Data
- Mer 4 novembre
- Ora
- 16:00
- Nota
- Prova dopo il lavoro
- ESITO PRATICA
- Nessuno. La pratica resta aperta.
- AZIONI AUTOMATICHE DOPO IL SALVATAGGIO
- Conta un tentativo in più sulla pratica
- Invia al cliente l'SMS di tentato contatto
- Porta la pratica in "Da richiamare"
- Il mio ricontatto

**Regole e note.**

- Non raggiunto è un riepilogo chiamata, non un esito, quindi la pratica resta aperta.  
  *Fonte: incontro di allineamento con A21.*
- Parte l'SMS di tentato contatto e la pratica passa in "Da richiamare".  
  *Fonte: Capitolato §8.1, Backlog E9.4*
- Dopo l'ultimo tentativo il sistema imposta l'esito pratica a Non canalizzato.  
  *Fonte: Capitolato §8.1, Backlog E3.5*
- L'operatore sceglie il motivo a mano. Il sistema telefonico non lo compila.  
  *Fonte: allineamento del 9 novembre 2026. L'elenco Nessuna risposta, Occupato, Numero errato: proposta digit.*
- Quando il cliente non è raggiunto, l'operatore può fissare un proprio ricontatto. È facoltativo.  
  *Fonte: Capitolato §9.1. Il Backlog E6.9 copre solo i ricontatti chiesti dal cliente.*
- Il ricontatto concordato è un orario promesso al cliente. Il mio ricontatto è un piano dell'operatore, quindi al cliente non viene dato un orario.  
  *Fonte: proposta digit.*
- L'orario deve rispettare l'intervallo minimo tra tentativi e gli orari di chiamata. L'SMS di tentato contatto parte comunque.  
  *Fonte: Backlog E3.5, E9.4*
- Il mio ricontatto è un promemoria e porta la pratica in cima alla lista di questo operatore. Un ricontatto concordato va in cima a tutta la coda.  
  *Fonte: allineamento del 9 novembre 2026. Backlog E3.6 per i ricontatti concordati.*

### Dopo · Da richiamare

**Scopo.** DOPO
> Da richiamare
> La pratica torna in coda. Dopo l'ultimo tentativo il sistema imposta Non canalizzato. Se l'operatore ha fissato un ricontatto, la pratica gli torna a quell'ora.

### Dopo · Non canalizzato

**Scopo.** END
> Non canalizzato
> La pratica si chiude. Non si apre nessun sinistro.

### Dopo · Di nuovo in coda

**Scopo.** DOPO
> Di nuovo in coda
> Il cliente riceve un SMS con l'orario concordato. A quell'ora la pratica va in testa alla coda e la chiamata riparte.

### A9 · Canalizzato

**Scopo.** Fine del flusso A. Il sinistro è aperto, quindi la pratica è Canalizzata con sottostato Sinistro aperto, e ora vive in MyCarSafe.

**Elementi visibili.**

- Pratica canalizzata
- Carrozzeria Uno · martedì 10 novembre, 10:00-11:00
- JOB MYCARSAFE
- JOB-004512
- Stato: Da accettare · Carrozzeria Uno
- FATTO IN AUTOMATICO
- ✓ Pratica creata in MyCarSafe
- ✓ Sottostato impostato a Sinistro aperto e pratica inviata alla carrozzeria
- ✓ SMS inviato al cliente ed email inviata alla carrozzeria, con la data della presa visione

**Regole e note.**

- Il sistema crea la pratica in MyCarSafe e la collega qui. Apri in MyCarSafe porta a quella pratica.  
  *Fonte: Backlog E2.8. Scheda e link: proposta digit.*
- Il link resta anche nella colonna della pratica, così l'operatore può ritrovarlo più tardi con la ricerca.  
  *Fonte: proposta digit.*
- Il link si apre in una nuova scheda, così il modulo call center resta aperto.  
  *Fonte: proposta digit, non presente nei documenti.*

### B6 · Canalizzato

**Scopo.** Fine del flusso B. Stessa schermata di A9.

**Elementi visibili.**

- Pratica canalizzata
- Carrozzeria Uno · martedì 10 novembre, 10:00-11:00
- JOB MYCARSAFE
- JOB-004513
- Stato: Da accettare · Carrozzeria Uno
- FATTO IN AUTOMATICO
- ✓ Pratica creata o aggiornata in MyCarSafe
- ✓ Appuntamento confermato ed email inviata alla carrozzeria
- ✓ Stato Canalizzato, sottostato Sinistro aperto, pratica inviata alla carrozzeria
- ✓ SMS inviato al cliente ed email inviata alla carrozzeria, con la data della presa visione

**Regole e note.**

- Tutte le note sono sulla schermata A9.  
  *Fonte: collegamento tra schermate.*

## 6. Altri percorsi e stati

### 4 · Chiamata in ingresso

**Scopo.** La pratica si apre prima della risposta. Rispondi porta alla schermata A3 o B3, a seconda del sinistro. L'operatore può anche rifiutare o trasferire.

**Elementi visibili.**

- Chiamata in ingresso
- Mario Bianchi sta richiamando
- Compagnia riconosciuta dal numero dedicato · Hai gestito tu questa pratica
- ULTIMO CONTATTO
- Ultimo tentativo ieri alle 16:40. Il cliente ha ricevuto l'SMS di tentato contatto.

**Regole e note.**

- La compagnia si ricava dal numero chiamato dal cliente, il cliente dal proprio numero.  
  *Fonte: Capitolato §4.2 e Backlog E4.5*
- La chiamata va all'operatore che ha gestito la pratica, o a un altro operatore se è occupato.  
  *Fonte: Capitolato §4.3, Backlog E4.6 ed E4.10*
- L'ultimo contatto mostra perché il cliente potrebbe richiamare.  
  *Fonte: Backlog E5.1 (storico tentativi) ed E9.4 (SMS). Mostrarlo qui: proposta digit.*
- L'operatore può trasferire prima di rispondere. Trasferisci apre la stessa lista di operatori della schermata 5.  
  *Fonte: proposta digit. Il Backlog E4.4 prevede Trasferisci nella barra telefonica.*
- Fase 2: un menu vocale o un agente AI potrebbe parlare prima con il cliente. Prima di rispondere, l'operatore vedrà cosa il cliente ha scelto o detto. Questo pannello lascia spazio per farlo.  
  *Fonte: allineamento del 9 novembre 2026. Backlog E14.7 ed E14.8 (fase 2).*
- **Da confermare** — Quando un operatore rifiuta, dove va la chiamata? Proponiamo il primo operatore disponibile, come quando l'operatore è occupato.  
  *Fonte: il Capitolato §4.3 copre l'operatore occupato, non la chiamata rifiutata.*

### 5 · In chiamata: trasferimento

**Scopo.** La lista si apre sotto il pulsante Trasferisci, così pratica e chiamata restano visibili. Si possono scegliere solo operatori disponibili.

**Elementi visibili.**

- ✓
- Carrozzeria
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- ✓ Saluto
- ✓ Proposta
- Chiusura
- SCRIPT
- Qui compare il testo dello script per questa fase.
- DATI DI APERTURA SINISTRO
- Data sinistro
- 12/10/2026
- Luogo
- Torino
- Cosa è successo
- —
- Interlocutore
- Veicolo marciante
- Sì
- Telefono di contatto
- +39 333 000 0000
- Trasferisci chiamata a
- Giulia B.
- Disponibile
- Marco D.
- In chiamata
- Laura P.
- In pausa

**Regole e note.**

- **Da confermare** — L'operatore parla prima con il collega, o la chiamata passa direttamente?  
  *Fonte: nessun documento copre questo caso. La risposta può dipendere dal Backlog E4.13.*
- **Da confermare** — Dopo un trasferimento, chi tiene il blocco della pratica e chi registra l'esito? Proponiamo l'operatore che riceve la chiamata.  
  *Fonte: il Backlog E5.2 copre il blocco, non i trasferimenti.*
- **Da confermare** — Chi può ricevere un trasferimento: solo lo stesso gruppo di operatori, o chiunque?  
  *Fonte: Backlog E4.9 ed E11.2 definiscono i gruppi, non le regole di trasferimento.*

### Tavola stati

### 6 · Trascrizione (operatore)

**Scopo.** L'operatore apre una chiamata passata dalla pratica. Qui rilegge cosa ha detto il cliente prima di richiamarlo.

**Elementi visibili.**

- Chiama Luca Neri
- In uscita dal numero dedicato di Compagnia Demo
- RIEPILOGO PRATICA
- Priorità alta · Ricontatto oggi alle 11:30 · Carrozzeria Carsafe a 4 km
- ATTIVITÀ RECENTE
- Ricontatto concordato per oggi alle 11:30
- Ultimo contatto: ieri alle 16:40
- Trascrizione e registrazione
- Chiudi
- ↗ Uscita · 02/11 16:40 · 00:45 · Giulia B.
- Tempo
- Operatore · 00:02
- Buongiorno, sono del call center Carsafe.
- Cliente · 00:06
- Sì, buongiorno.
- Operatore · 00:11
- La chiamo per il suo sinistro. È un buon momento?
- Cliente · 00:17
- Adesso no. Mi richiami domani, per favore.
- Operatore · 00:24
- Certo. A che ora le va bene?
- Cliente · 00:31
- Verso le 11:30.

**Regole e note.**

- L'operatore apre una chiamata dallo Storico chiamate nella colonna della pratica. Il pannello tiene la pratica a vista.  
  *Fonte: proposta digit.*
- Hanno un link solo le chiamate in cui qualcuno ha parlato. Non c'è link se la compagnia non consente la registrazione.  
  *Fonte: Capitolato §13.1, Backlog E1.4. La regola del link: proposta digit.*
- Riproduci è disattivato durante una chiamata in corso, così l'operatore non ascolta una registrazione mentre parla con un cliente. La lettura funziona comunque.  
  *Fonte: proposta digit, non presente nei documenti.*
- Il sistema registra ogni apertura di una registrazione.  
  *Fonte: Backlog E15.4*
- **Da confermare** — Gli operatori possono ascoltare le registrazioni o solo leggere le trascrizioni? Potrebbero sentire chiamate dei colleghi, quindi A21 e il DPO devono verificarlo.  
  *Fonte: Capitolato §13.1, Statuto dei Lavoratori art. 4. Il Backlog E4.12 cita solo il supervisore.*

### 8 · Pratica con un altro numero

**Scopo.** L'altro numero compare sulla pratica. L'operatore lo chiama da qui, non da una tastiera separata.

**Elementi visibili.**

- Chiama Mario Bianchi
- In uscita dal numero dedicato di Compagnia Demo
- ALTRO NUMERO SU QUESTA PRATICA
- Giorgio Bianchi (fittizio) · Zio · +39 333 000 1111
- RIEPILOGO PRATICA
- Priorità alta · Scade oggi alle 17:00 · Carrozzeria Carsafe a 4 km
- ATTIVITÀ RECENTE
- Altro numero aggiunto oggi alle 11:42
- Ultima chiamata: oggi alle 11:42, ricontatto concordato

**Regole e note.**

- L'altro numero resta sulla pratica, così lo vede qualsiasi operatore che ci lavora.  
  *Fonte: proposta digit, non presente nei documenti.*
- Barra telefonica e Storico chiamate indicano la persona chiamata, così l'operatore usa il nome giusto.  
  *Fonte: Backlog E4.7. Indicare il nome della persona: proposta digit.*
- Se questa persona richiama, la pratica può aprirsi da sola, perché il numero è sulla pratica.  
  *Fonte: Backlog E4.5 ed E4.10. Usare questo numero: proposta digit.*
- **Da confermare** — Lo script cambia quando l'operatore parla con qualcuno che non è il cliente?  
  *Fonte: il Capitolato §12.1 organizza gli script solo per compagnia e tipo di sinistro.*

### 9 · Coda vuota

**Scopo.** Stessa schermata di A1, quando l'operatore non ha pratiche da lavorare.

**Elementi visibili.**

- Coda di lavoro
- 0 pratiche assegnabili
- Cerca per nome, numero sinistro, compagnia, targa
- Tutte
- Sinistro non aperto
- Sinistro aperto
- Da richiamare
- In attesa sinistro
- Nessuna pratica assegnabile
- Prossimo incarico si riattiva quando ne arriva una

**Regole e note.**

- Prossimo incarico è disattivato mentre la coda è vuota. Si attiva quando arriva una pratica.  
  *Fonte: proposta digit, non presente nei documenti.*
- L'operatore può comunque cercare e andare in pausa.  
  *Fonte: proposta digit, non presente nei documenti.*

### 10 · Pratica bloccata

**Scopo.** Stessa schermata di A2, quando un altro operatore sta lavorando sulla pratica. Questo operatore può leggerla ma non chiamare.

**Elementi visibili.**

- Giulia B. sta lavorando su questa pratica
- Dalle 11:15 · Sola lettura
- RIEPILOGO PRATICA
- Priorità alta · Scade domani · Carrozzeria Carsafe a 7 km
- ATTIVITÀ RECENTE
- Incarico ricevuto il 02/11
- Nessuna chiamata finora

**Regole e note.**

- Gli altri operatori vedono chi sta lavorando sulla pratica e possono solo leggerla.  
  *Fonte: Backlog E5.2*
- Il supervisore può sbloccare una pratica rimasta bloccata, ad esempio dopo una disconnessione. Gli operatori non vedono questo pulsante.  
  *Fonte: Backlog E5.3. Nasconderlo agli operatori: proposta digit.*
- L'operatore arriva qui dalla ricerca, o da una riga della coda che mostra chi sta lavorando sulla pratica.  
  *Fonte: proposta digit.*

### 11 · Chiamata non possibile

**Scopo.** Stessa schermata di A2, quando la pratica non si può chiamare in questo momento. La schermata dice perché.

**Elementi visibili.**

- Chiama Mario Bianchi
- Fuori dagli orari di chiamata consentiti
- Le chiamate sono consentite dalle 9:00.
- RIEPILOGO PRATICA
- Priorità alta · Scade oggi alle 17:00 · Carrozzeria Carsafe a 4 km
- ATTIVITÀ RECENTE
- Ultimo tentativo: ieri alle 16:40, occupato
- SMS di tentato contatto inviato ieri alle 16:41

**Regole e note.**

- Fuori dagli orari di chiamata, Chiama è disattivato e la schermata mostra il motivo.  
  *Fonte: Backlog E3.5. Mostrare il motivo: proposta digit.*
- Anche il backend blocca la chiamata. La schermata si limita a spiegarlo.  
  *Fonte: Backlog E3.5*
- Il limite di tentativi e l'intervallo minimo tra tentativi usano questa stessa schermata, ognuno con il proprio messaggio.  
  *Fonte: Backlog E3.5*
- Le 9:00 sono un esempio inventato.  
  *Fonte: il Backlog E3.5 chiede orari di chiamata ma non indica gli orari.*

### 12 · Promemoria ricontatto

**Scopo.** Stessa schermata di A1. Il promemoria compare sopra qualsiasi schermata l'operatore stia usando.

**Elementi visibili.**

- Coda di lavoro
- 14 pratiche assegnabili
- Cerca per nome, numero sinistro, compagnia, targa
- ◆ Ricontatto concordato alle 11:30
- Luca Neri (fittizio) · sale in testa alla coda all'orario concordato
- ◇ Mio ricontatto alle 16:00
- Sara Gallo (fittizia) · impostato da te dopo una mancata risposta
- Tutte
- Sinistro non aperto
- Sinistro aperto
- Da richiamare
- In attesa sinistro
- Priorità
- Cliente
- Compagnia
- Sinistro
- Stato
- Tentativi
- Carrozzeria
- Scadenza
- In lavorazione
- ▲
- Alta
- Mario Bianchi (fittizio)
- Compagnia Demo
- ○ Non aperto
- Livello 1
- 2 di 5
- 4 km
- Oggi 17:00
- Anna Rossi (fittizia)
- ● SN-000118
- Livello 2
- 1 di 5
- Oggi 18:00
- Paolo Verdi (fittizio)
- Compagnia Test
- Nuovo contatto
- 0 di 5
- 7 km
- Domani
- Bloccata: Giulia B.
- ■
- Media
- Sara Gallo (fittizia)
- 9 km
- Luigi Conti (fittizio)
- ● SN-000097
- 3 di 5
- Elena Riva (fittizia)
- 12 km
- Tra 2 giorni
- ●
- Bassa
- Marco Testa (fittizio)
- 14 km
- Tra 3 giorni
- ◆ RICONTATTO CONCORDATO
- Tra 5 minuti: Luca Neri (fittizio)
- Concordato per le 11:30

**Dati di esempio.**

- Riga 1: ▲ · Alta · Mario Bianchi (fittizio) · Compagnia Demo · ○ Non aperto · Livello 1 · Da richiamare · 2 di 5 · 4 km · Oggi 17:00
- Riga 2: ▲ · Alta · Anna Rossi (fittizia) · Compagnia Demo · ● SN-000118 · Livello 2 · Da richiamare · 1 di 5 · 4 km · Oggi 18:00
- Riga 3: ▲ · Alta · Paolo Verdi (fittizio) · Compagnia Test · ○ Non aperto · Livello 1 · Nuovo contatto · 0 di 5 · 7 km · Domani · Bloccata: Giulia B.
- Riga 4: ■ · Media · Sara Gallo (fittizia) · Compagnia Test · ○ Non aperto · Livello 1 · Da richiamare · 1 di 5 · 9 km · Domani
- Riga 5: ■ · Media · Luigi Conti (fittizio) · Compagnia Demo · ● SN-000097 · Livello 2 · Da richiamare · 3 di 5 · 9 km · Domani
- Riga 6: ■ · Media · Elena Riva (fittizia) · Compagnia Test · ○ Non aperto · Livello 1 · Da richiamare · 1 di 5 · 12 km · Tra 2 giorni
- Riga 7: ● · Bassa · Marco Testa (fittizio) · Compagnia Demo · ○ Non aperto · Livello 1 · Nuovo contatto · 0 di 5 · 14 km · Tra 3 giorni

**Regole e note.**

- Un popup avvisa l'operatore prima di un ricontatto pianificato.  
  *Fonte: Capitolato §9.1, Backlog E6.10*
- Ricontatto concordato e Mio ricontatto hanno un aspetto diverso. Ognuno ha colore, simbolo ed etichetta propri, così il colore non è l'unico segnale.  
  *Fonte: allineamento del 9 novembre 2026. Colori, simboli ed etichette: proposta digit.*

### 13 · Nessuna carrozzeria disponibile

**Scopo.** Stessa schermata di A3, quando nessuna carrozzeria è entro il limite di zona.

**Elementi visibili.**

- 1
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- ✓ Saluto
- Proposta
- Chiusura
- SCRIPT
- Qui compare il testo dello script per questa fase.
- Via Esempio 1, Torino
- da anagrafica cliente
- Mappa
- Solo cliente:
- nessuna carrozzeria entro il limite
- RETE CARSAFE · PER DISTANZA STRADALE
- Nessuna carrozzeria entro il limite di zona
- Il limite arriva dalla configurazione

**Regole e note.**

- Il limite di zona fissa a che distanza può essere una carrozzeria. Cambia per zona.  
  *Fonte: Capitolato §7.1, Backlog E1.7*
- L'operatore può provare un altro indirizzo, ad esempio il luogo di lavoro del cliente.  
  *Fonte: Capitolato §5.1, Backlog E7.2*
- Continua è disattivato perché non c'è nessuna carrozzeria da scegliere.  
  *Fonte: proposta digit, non presente nei documenti.*

### 15 · Numero su più pratiche

**Scopo.** Stessa schermata della 4, quando il numero del chiamante è su più pratiche.

**Elementi visibili.**

- Chiamata in ingresso
- Mario Bianchi sta richiamando
- Compagnia riconosciuta dal numero dedicato · Questo numero è su 2 pratiche
- PRATICHE CON QUESTO NUMERO
- Sinistro del 12/10
- Compagnia Demo
- Sinistro del 03/06

**Regole e note.**

- La compagnia si ricava dal numero chiamato, che può restringere la lista.  
  *Fonte: Capitolato §4.2, Backlog E4.5*
- La colonna laterale mostra la prima pratica finché l'operatore non ne apre un'altra.  
  *Fonte: proposta digit, non presente nei documenti.*
- **Da confermare** — Quale pratica mostrare per prima? Proponiamo la pratica aperta più recente della compagnia chiamata.  
  *Fonte: il Backlog E4.5 presuppone una sola pratica.*
- **Da confermare** — Se le pratiche hanno operatori diversi, chi riceve la chiamata?  
  *Fonte: Capitolato §4.2, Backlog E4.10*

### 16 · Numero non riconosciuto

**Scopo.** Stessa schermata della 4, quando il numero del chiamante non

**Elementi visibili.**

- Chiamata in ingresso
- Numero sconosciuto
- Compagnia riconosciuta dal numero dedicato · Nessuna pratica trovata
- TROVA LA PRATICA
- Rispondi per avviare la ricerca: prima la targa, poi il cogn

**Regole e note.**

- La compagnia è nota dal numero chiamato, anche se il chiamante non lo è.  
  *Fonte: Capitolato §4.2*
- L'operatore risponde e segue una ricerca guidata: prima la t  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026*
- Se non trova la pratica, l'operatore rimanda il cliente alla  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026. Capitolat*

### 7 · Aggiungi un altro numero

**Scopo.** Durante la chiamata il cliente chiede di chiamare un'altra persona. Il numero viene salvato sulla pratica, così la chiamata resta collegata.

**Elementi visibili.**

- 1
- Carrozzeria
- 2
- Appuntamento
- 3
- Dati sinistro
- 4
- Chiudi chiamata
- ✓ Saluto
- Proposta
- Chiusura
- SCRIPT
- Qui compare il testo dello script per questa fase.
- Via Esempio 1, Torino
- da anagrafica cliente
- Mappa
- Cliente e carrozzerie:
- segnaposto numerati, non solo colore
- RETE CARSAFE · PER DISTANZA STRADALE
- Carrozzeria Uno
- 4,2 km · 12 min
- 8 pratiche aperte
- Carrozzeria Due
- 6,8 km · 18 min
- 3 pratiche aperte
- Carrozzeria Tre
- 9,1 km · 21 min
- 15 pratiche aperte
- Carrozzeria Quattro
- 11,4 km · 26 min
- 5 pratiche aperte
- Aggiungi un altro numero
- Chiudi
- Salvato solo su questa pratica. L'anagrafica del cliente non cambia.
- Nome
- Giorgio Bianchi (fittizio)
- Rapporto con il cliente
- Zio
- Numero di telefono
- +39 333 000 1111

**Regole e note.**

- Proponiamo un numero salvato sulla pratica, non una tastiera libera. Una tastiera libera permetterebbe chiamate senza pratica, senza numero della compagnia e senza limite di tentativi.  
  *Fonte: proposta digit, basata sul Backlog E3.5 ed E4.3.*
- La chiamata passa dal backend, così è collegata a questa pratica e usa il numero dedicato della compagnia.  
  *Fonte: Backlog E4.3*
- Il numero resta su questa pratica. L'anagrafica del cliente non cambia.  
  *Fonte: proposta digit. Il Capitolato §5.1 tratta allo stesso modo un indirizzo diverso.*
- Il link è nella colonna della pratica, quindi è disponibile durante la chiamata.  
  *Fonte: proposta digit, non presente nei documenti.*
- **Da confermare** — Possiamo chiamare e salvare una persona che non è il cliente? Il parere legale dovrebbe coprire questo punto.  
  *Fonte: Backlog E15.1*
- **Da confermare** — Una chiamata a questo numero conta come tentativo sulla pratica? Chi riceve l'SMS: il cliente o questa persona?  
  *Fonte: Backlog E3.5 ed E9.4 riguardano solo il cliente.*

### 16a · Ricerca per targa

**Scopo.** Stessa schermata della 16, dopo Rispondi. Passo 1: l'operato

**Elementi visibili.**

- In chiamata
- Trova la pratica
- Compagnia Demo riconosciuta dal numero dedicato · Numero non
- TROVA LA PRATICA
- 1 · Targa
- 2 · Cognome
- Di’: «Mi può dire la targa del veicolo?»
- GH 789 JK
- Nessuna pratica con targa GH 789 JK
- Cercato tra le pratiche di Compagnia Demo. Verif

**Regole e note.**

- Dopo la risposta, l'operatore chiede prima la targa. Se non  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026*
- La ricerca copre solo le pratiche della compagnia chiamata.  
  *Fonte: Capitolato §4.2, allineamento del 9 novembre 2026 (pe*

### 16b · Ricerca per cognome

**Scopo.** Passo 2: la targa non è stata trovata. L'operatore chiede il

**Elementi visibili.**

- In chiamata
- Trova la pratica
- Compagnia Demo riconosciuta dal numero dedicato · Numero non
- TROVA LA PRATICA
- ✕ Targa · non trovata
- 2 · Cognome
- Di’: «Mi può dire il suo cognome, per favore?»
- Bianchi
- 2 PRATICHE PER «BIANCHI» · COMPAGNIA DEMO
- Mario Bianchi · AB 123 CD
- Sinistro del 12/10 · Via Esempio 1, Torino
- Laura Bianchi · EF 456 GH
- Sinistro del 28/09 · Via Prova 8, Milano
- Prima di Apri, verifica con il cliente il nome e
- Non è nell'elenco?

**Regole e note.**

- Se la targa non viene trovata, l'operatore chiede il cognome  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026*
- Apri carica la pratica nelle colonne laterali, come nella sc  
  *Fonte: proposta digit, non presente nei documenti.*
- **Da confermare** — Dopo l'apertura, l'operatore deve aggiungere il numero del c  
  *Fonte: il Capitolato §4.2 collega un numero a una pratica. (*

### 16c · Nessuna pratica trovata

**Scopo.** Nessuna delle due ricerche trova una pratica. L'operatore ri

**Elementi visibili.**

- Chiamata terminata
- Nessuna pratica trovata
- Targa e cognome cercati tra le pratiche di Compagnia Demo
- COSA DIRE AL CLIENTE
- ✕ Targa · non trovata
- ✕ Cognome · non trovato
- Di’: «Non trovo il suo sinistro. Contatti Compag
- Compagnia Demo · Linea sinistri
- 800 000 000 (fittizio)
- Dalla configurazione compagnia
- RIEPILOGO CHIAMATA
- Chiamante non trovato · rimandato alla compagnia
- Nessuna pratica collegata a questa chiamata.
- Scrivi una nota (facoltativa)…

**Regole e note.**

- Se nessuna ricerca trova una pratica, l'operatore invita il  
  *Fonte: riscontro A21 sui mockup, 23 novembre 2026*
- Il contatto della compagnia viene dalla configurazione compa  
  *Fonte: proposta digit, non presente nei documenti.*
- Fase 2: un agente AI può gestire per primo i chiamanti non r  
  *Fonte: Backlog E14.2, E14.4 ed E14.6 (fase 2)*
- **Da confermare** — Quale contatto vuole dare ogni compagnia? Serve un campo nel  
  *Fonte: proposta digit. Configurazione compagnia: Backlog da*

### Dopo · Di nuovo in coda (16c)

**Scopo.** DOPO
> Di nuovo in coda
> L'operatore è libero per il prossimo incarico. Nessuna prati

### Dopo · La pratica si apre (16a, 16b)

**Scopo.** DOPO
> La pratica si apre nella chiamata
> Le colonne laterali si compilano, come nella schermata 4. La

---

## 7. Open questions in the file

Marked **Da confermare** in Figma; not requirements.

- I documenti non dicono quando inizia il blocco. Proponiamo all'apertura della pratica, fino a Torna alla coda.  
  *Fonte: proposta digit, non presente nei documenti.*
- Ogni file di import riporta il tipo di sinistro? Una pratica di secondo livello arriva sempre con il numero di sinistro?  
  *Fonte: piano di progetto, formati di import attesi da A21 entro il 13 novembre. Il Backlog E2.9 indica il numero di sinistro come possibile chiave di abbinamento.*
- L'appuntamento si prenota al salvataggio, ma la carrozzeria lo viene a sapere solo all'apertura del sinistro. Cosa succede se la data passa prima?  
  *Fonte: Capitolato §3.1 e §9.2*
- Livello 1: quando la pratica si chiude senza sinistro, la compagnia riceve comunque l'esito? Quale sottostato prende la pratica?  
  *Fonte: Backlog E10.2. Allineamento del 9 novembre 2026.*
- Quali sono i sottostati attuali? Nessun documento li elenca, quindi questi sono segnaposto. Possiamo riprenderli dal portale esistente.  
  *Fonte: Capitolato §8.2*
- Non è ancora deciso come si recupera il numero. (La compagnia risponde via email, o qualcuno deve chiamare o controllare un portale? Se dopo qualche giorno non arriva risposta, chi sollecita la compagnia?)  
  *Fonte: nota al Capitolato §3.3, punti aperti del Backlog*
- Chi apre il sinistro: la compagnia o l'operatore? Se è la compagnia, questa lista serve solo a seguire le pratiche. Se è l'operatore, è una lista di lavoro.  
  *Fonte: incontro di allineamento con A21, nota al Capitolato §3.3*
- Tutti gli operatori vedono questa lista. Si intendono tutti gli operatori della compagnia della pratica? Gli operatori vedono solo le pratiche delle proprie compagnie.  
  *Fonte: allineamento del 9 novembre 2026.*
- Quando un operatore rifiuta, dove va la chiamata? Proponiamo il primo operatore disponibile, come quando l'operatore è occupato.  
  *Fonte: il Capitolato §4.3 copre l'operatore occupato, non la chiamata rifiutata.*
- L'operatore parla prima con il collega, o la chiamata passa direttamente?  
  *Fonte: nessun documento copre questo caso. La risposta può dipendere dal Backlog E4.13.*
- Dopo un trasferimento, chi tiene il blocco della pratica e chi registra l'esito? Proponiamo l'operatore che riceve la chiamata.  
  *Fonte: il Backlog E5.2 copre il blocco, non i trasferimenti.*
- Chi può ricevere un trasferimento: solo lo stesso gruppo di operatori, o chiunque?  
  *Fonte: Backlog E4.9 ed E11.2 definiscono i gruppi, non le regole di trasferimento.*
- Gli operatori possono ascoltare le registrazioni o solo leggere le trascrizioni? Potrebbero sentire chiamate dei colleghi, quindi A21 e il DPO devono verificarlo.  
  *Fonte: Capitolato §13.1, Statuto dei Lavoratori art. 4. Il Backlog E4.12 cita solo il supervisore.*
- Lo script cambia quando l'operatore parla con qualcuno che non è il cliente?  
  *Fonte: il Capitolato §12.1 organizza gli script solo per compagnia e tipo di sinistro.*
- Quale pratica mostrare per prima? Proponiamo la pratica aperta più recente della compagnia chiamata.  
  *Fonte: il Backlog E4.5 presuppone una sola pratica.*
- Se le pratiche hanno operatori diversi, chi riceve la chiamata?  
  *Fonte: Capitolato §4.2, Backlog E4.10*
- Possiamo chiamare e salvare una persona che non è il cliente? Il parere legale dovrebbe coprire questo punto.  
  *Fonte: Backlog E15.1*
- Una chiamata a questo numero conta come tentativo sulla pratica? Chi riceve l'SMS: il cliente o questa persona?  
  *Fonte: Backlog E3.5 ed E9.4 riguardano solo il cliente.*
- Dopo l'apertura, l'operatore deve aggiungere il numero del c  
  *Fonte: il Capitolato §4.2 collega un numero a una pratica. (*
- Quale contatto vuole dare ogni compagnia? Serve un campo nel  
  *Fonte: proposta digit. Configurazione compagnia: Backlog da*

---

## 8. Mapping to this PoC (implementation notes)

| Wireframe area | Current PoC | Gap |
| --- | --- | --- |
| Queue A1 | cases table + queue tabs | filters by claim state, callback banners, attempts, distance, due, working operator, “Prossimo incarico” |
| Preview A2 | case detail page | three-column layout, operator lock, recent activity, diary split internal/external |
| Wrap-up A6/2/3 | CDR disposition only | per-call summary, per-case outcome, substates, callback, appointment, claim number |
| Waiting list A7/A8 | none | claim-state queue + claim number entry |
| Post-call A9 | none | “Canalizzato” confirmation with external job link |
| Edge screens | partial | blocked case, empty queue, call window, reminder, unknown number |

`CaseStatus` stays for assignment/telephony; the business `Stato` is added alongside it.
Real SMS/email delivery and MyCarSafe job creation are out of scope and will be simulated.
