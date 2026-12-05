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

## Funzioni del MVP

- splash screen, icona e tema chiaro/scuro in stile Breeze (segue Plasma);
- configurazione account Gmail automatica e accesso automatico da KDE Wallet;
- connessione IMAP persistente (apertura dei messaggi rapida);
- risposta ai messaggi;
- ricerca nei messaggi caricati;
- visualizzazione cartelle, elenco messaggi e corpo del messaggio;
- aggiornamento della cartella selezionata;
- composizione e invio tramite SMTP;
- formati plain text e HTML (visualizzati come testo, senza eseguire contenuti web);
- cancellazione e timeout delle operazioni di rete.
