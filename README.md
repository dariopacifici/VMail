# VMail

Client di posta desktop dedicato a Gmail per KDE Plasma su Debian, realizzato in
C# con Avalonia e MailKit.

## Requisiti

- .NET SDK 10
- Un account `@gmail.com` con IMAP abilitato
- Linux con X11 o Wayland

## Avvio

```bash
dotnet restore
dotnet run --project src/VMail
```

## Installazione nel menu di KDE

```bash
./packaging/install.sh      # compila e installa in ~/.local (icone + voce di menu)
./packaging/uninstall.sh    # rimuove l'applicazione
```

Eseguire i test con:

```bash
dotnet test VMail.sln
```

## Accesso a Gmail

VMail supporta esclusivamente account Gmail e configura da solo
`imap.gmail.com:993` (SSL) e `smtp.gmail.com:587` (STARTTLS).

Google non accetta la password normale dell'account: serve una **password per le
app** (16 lettere), generabile su <https://myaccount.google.com/apppasswords>
dopo aver attivato la verifica in due passaggi. Gli spazi copiati vengono ignorati.

La password va inserita **una sola volta**: VMail la salva cifrata in
**KDE Wallet** (D-Bus `org.kde.kwalletd6`, cartella `VMail`) e al successivo avvio
accede in automatico. «Esci e dimentica la password» la rimuove dal portafoglio.
Se KDE Wallet non è disponibile la password resta solo in memoria.

## Dati locali

Le impostazioni non sensibili (nome, indirizzo) sono in
`$XDG_CONFIG_HOME/VMail/settings.json` (oppure `~/.config/VMail/settings.json`).
La password non viene mai scritta su file.

## Funzioni

- splash screen, icona e tema chiaro/scuro in stile Breeze (segue Plasma);
- configurazione Gmail automatica e accesso automatico da KDE Wallet;
- connessione IMAP persistente (apertura dei messaggi rapida);
- **cartelle ed etichette ad albero**: le sotto-etichette Gmail (`Lavori/Kiraz`) sono
  raggruppate sotto la principale, i gruppi e le sezioni si aprono/chiudono e lo stato
  viene ricordato; un gruppo chiuso mostra i non letti di tutte le sue sotto-etichette;
- **gestione etichette** (pulsante `+` e tasto destro): crea, crea sotto-etichetta,
  rinomina o sposta sotto un'altra etichetta, elimina (i messaggi restano in «Tutti i messaggi»);
- **azioni sui messaggi**, anche su selezioni multiple (Ctrl/Shift + clic): archivia (`E`),
  elimina (`Canc`, va nel Cestino; dal Cestino elimina definitivamente), sposta in…,
  segna come letto/non letto; aprire un messaggio lo segna come letto;
- **Posticipa** (più tardi oggi, domani, weekend, settimana prossima o data/ora a scelta);
- **Programma invio** dalla finestra di composizione, con la cartella «Programmati» per
  modificare, inviare subito o annullare;
- risposta ai messaggi, ricerca nei messaggi caricati, notifiche desktop;
- icona nel vassoio di sistema: chiudendo la finestra VMail resta attivo; un secondo
  avvio riporta in primo piano quello già aperto.

### Posticipa e invio programmato

Gmail non rende disponibili queste due funzioni via IMAP, quindi VMail le gestisce in locale:

- un messaggio posticipato viene spostato nell'etichetta Gmail **Posticipati** e
  all'ora scelta torna in Posta in arrivo come non letto;
- un invio programmato resta nella coda locale e viene spedito all'ora scelta
  (in caso di errore riprova ogni 5 minuti).

L'orario e la coda sono salvati in `~/.config/VMail/state.json` (permessi 600).
VMail deve essere in esecuzione, anche solo nel vassoio, all'ora scelta; altrimenti
esegue quanto scaduto al successivo avvio. Per non perdere nulla conviene avviarlo
con la sessione (Impostazioni di sistema → Avvio automatico → aggiungi VMail).
