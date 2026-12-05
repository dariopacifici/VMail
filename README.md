<p align="center">
  <img src="packaging/vmail-128.png" width="96" alt="VMail">
</p>

<h1 align="center">VMail</h1>
<p align="center"><b>Client di posta desktop per Gmail</b> — Linux · Windows · macOS<br>
<sub>C# · .NET 10 · Avalonia · MailKit — by _dpDev</sub></p>

---

VMail è un client di posta leggero per Gmail. Si configura da solo (IMAP/SMTP di Google),
tiene la password nel portachiavi del sistema operativo e offre etichette ad albero, allegati,
posticipa e invio programmato.

## Indice

- [Funzioni](#funzioni)
- [Installazione](#installazione)
  - [Linux](#linux)
  - [Windows](#windows)
  - [macOS](#macos)
- [Primo accesso a Gmail](#primo-accesso-a-gmail)
- [Allegati](#allegati)
- [Posticipa e invio programmato](#posticipa-e-invio-programmato)
- [Scorciatoie da tastiera](#scorciatoie-da-tastiera)
- [Dove sono i dati](#dove-sono-i-dati)
- [Sicurezza e privacy](#sicurezza-e-privacy)
- [Compilare dai sorgenti](#compilare-dai-sorgenti)
- [Creare i pacchetti](#creare-i-pacchetti)
- [Pubblicare una release](#pubblicare-una-release)
- [Struttura del progetto](#struttura-del-progetto)
- [Risoluzione dei problemi](#risoluzione-dei-problemi)
- [Limiti noti](#limiti-noti)

## Funzioni

- **Configurazione automatica di Gmail**: `imap.gmail.com:993` (SSL) e `smtp.gmail.com:587` (STARTTLS).
- **Accesso automatico**: la password per le app va inserita una volta sola e resta cifrata nel
  portachiavi del sistema (vedi [Sicurezza e privacy](#sicurezza-e-privacy)).
- **Allegati completi**:
  - graffetta nell'elenco per i messaggi che hanno allegati;
  - pannello allegati nel messaggio con tipo, nome e dimensione: **Apri** con l'applicazione
    predefinita, **Salva con nome…**, **Salva tutti** in una cartella (senza sovrascrivere);
  - doppio clic su un allegato per aprirlo;
  - inclusi i messaggi allegati (`.eml`) e le immagini inline con nome file;
  - **Allega** in composizione con selezione multipla o **trascinando i file** nella finestra;
  - **Inoltra** un messaggio con tutti i suoi allegati;
  - allegati anche negli **invii programmati**;
  - controllo del limite di 25 MB di Gmail.
- **Cartelle ed etichette ad albero**: le sotto-etichette Gmail (`Lavori/Kiraz`) sono raggruppate
  sotto la principale; gruppi e sezioni si aprono e chiudono e lo stato viene ricordato; un gruppo
  chiuso mostra i non letti di tutte le sue sotto-etichette.
- **Gestione etichette** (pulsante `+` e tasto destro): crea, crea sotto-etichetta, rinomina o
  sposta sotto un'altra etichetta, elimina (i messaggi restano in «Tutti i messaggi»).
- **Azioni sui messaggi**, anche su più messaggi insieme (Ctrl/Shift + clic): archivia, elimina
  (va nel Cestino; dal Cestino elimina definitivamente), sposta in…, segna come letto/non letto.
  Aprire un messaggio lo segna come letto.
- **Rispondi** e **Inoltra**, ricerca nei messaggi caricati.
- **Posticipa** (più tardi oggi, domani, weekend, settimana prossima o data e ora a scelta).
- **Programma invio** dalla finestra di composizione, con la cartella «Programmati» per modificare,
  inviare subito o annullare.
- **Notifiche native**: notify-send su Linux, Centro notifiche su macOS, notifiche toast su Windows.
- **Icona nell'area di notifica / barra dei menu**: chiudendo la finestra VMail resta attivo; un
  secondo avvio riporta in primo piano quello già aperto.
- Tema chiaro/scuro che segue il sistema, splash screen, interfaccia in italiano.

## Installazione

I pacchetti pronti si trovano nella pagina
[**Releases**](https://github.com/dariopacifici/VMail/releases). Sono *autonomi*: **non serve
installare .NET**.

| Sistema | File | Requisiti |
|---|---|---|
| Debian / Ubuntu / Mint | `vmail_<versione>_amd64.deb` (o `_arm64`) | Debian 12+, Ubuntu 22.04+ |
| Altre distribuzioni Linux | `vmail-<versione>-linux-x64.tar.gz` (o `-arm64`) | glibc, X11 o Wayland (XWayland) |
| Windows | `VMail-Setup-<versione>-win-x64.exe` (o `-arm64`) | Windows 10 1809+ / Windows 11, 64 bit |
| Windows portatile | `VMail-<versione>-win-x64.zip` | come sopra |
| macOS Apple Silicon (M1–M4) | `VMail-<versione>-macos-arm64.dmg` | macOS 12 Monterey o successivo |
| macOS Intel | `VMail-<versione>-macos-x64.dmg` | macOS 12 Monterey o successivo |

### Linux

**Debian / Ubuntu (.deb)** — installazione di sistema in `/opt/vmail`:

```bash
sudo apt install ./vmail_1.1.0_amd64.deb
```

VMail compare nel menu delle applicazioni (Internet → VMail) e si avvia anche con `vmail`.
Per rimuoverlo: `sudo apt remove vmail`.

**Qualsiasi distribuzione (.tar.gz)** — installazione per l'utente corrente, senza `sudo`:

```bash
tar xzf vmail-1.1.0-linux-x64.tar.gz
cd vmail-1.1.0-linux-x64
./install.sh        # installa in ~/.local (programma, icone, voce di menu)
./uninstall.sh      # per rimuoverlo
```

Si può cambiare la destinazione con `PREFIX=/percorso ./install.sh`.

**Dipendenze consigliate**

- `libnotify-bin` per le notifiche (`notify-send`);
- un portachiavi: su **KDE Plasma** è usato KDE Wallet (già presente); su **GNOME**, Xfce,
  Cinnamon ecc. serve `libsecret-tools` (comando `secret-tool`) con GNOME Keyring o KeePassXC;
- per l'icona nell'area di notifica su GNOME serve l'estensione *AppIndicator and KStatusNotifierItem
  Support*. Senza area di notifica, chiudere la finestra chiude VMail.

### Windows

1. Scarica ed esegui `VMail-Setup-<versione>-win-x64.exe`.
2. L'installazione è **per l'utente corrente** e non chiede i diritti di amministratore
   (all'avvio si può scegliere «per tutti gli utenti»).
3. Opzioni: icona sul desktop e **avvio automatico all'accesso** (consigliato se usi posticipa e
   invio programmato).

VMail compare nel menu Start; si disinstalla da *Impostazioni → App*.

> **SmartScreen**: l'installer non è firmato con un certificato commerciale, quindi Windows può
> mostrare «Windows ha protetto il PC». Scegli **Ulteriori informazioni → Esegui comunque**.

**Versione portatile**: estrai lo `.zip` in una cartella qualsiasi e avvia `VMail.exe`.

### macOS

1. Apri il `.dmg` adatto al tuo Mac (Apple Silicon = `arm64`, Intel = `x64`; lo vedi in
   *Menu Apple → Informazioni su questo Mac*).
2. Trascina **VMail** nella cartella **Applicazioni**.
3. Al primo avvio, poiché l'app non è notarizzata da Apple, macOS la blocca:
   - macOS 15 Sequoia: prova ad aprirla, poi vai in *Impostazioni di Sistema → Privacy e
     sicurezza* e premi **Apri comunque**;
   - macOS 12–14: tasto destro (o Ctrl + clic) su VMail → **Apri** → **Apri**;
   - in alternativa, da Terminale: `xattr -dr com.apple.quarantine /Applications/VMail.app`

Al primo salvataggio della password macOS può chiedere il permesso di accedere al Portachiavi:
scegli **Consenti sempre**. Per le notifiche, consentile a «Script Editor»/«osascript» in
*Impostazioni → Notifiche* se non compaiono.

## Primo accesso a Gmail

VMail funziona con gli account **`@gmail.com`** con IMAP abilitato.

Google non accetta la password normale dell'account da client IMAP: serve una
**password per le app** (16 lettere).

1. Attiva la **verifica in due passaggi** sul tuo account Google.
2. Apri <https://myaccount.google.com/apppasswords> (anche dal link «Generala qui ↗» nella
   schermata di accesso) e crea una password chiamata «VMail».
3. In VMail inserisci nome, indirizzo Gmail e la password per le app (gli spazi vengono ignorati),
   lascia attivo **Ricorda la password** e premi **Accedi**.

Dai prossimi avvii l'accesso è automatico. Se la password viene revocata su Google, VMail la
dimentica e la richiede. Il menu dell'account offre **Esci e dimentica la password**.

Se l'accesso viene rifiutato, verifica in Gmail → *Impostazioni → Inoltro e POP/IMAP* che
l'**accesso IMAP** sia attivo.

## Allegati

**Ricevere**

- Nell'elenco dei messaggi la 📎 indica quelli con allegati.
- Aprendo il messaggio, in fondo compare il riquadro allegati con numero e dimensione totale.
- Per ogni allegato: **Apri** (icona ↗ o doppio clic) lo apre con l'applicazione predefinita del
  sistema; **Salva** (icona ⬇) chiede dove salvarlo. **Salva tutti** li scrive in una cartella:
  se un file con lo stesso nome esiste già, viene salvato come `nome (2).ext`.
- I file eseguibili e gli script (`.exe`, `.bat`, `.msi`, `.js`, `.vbs`, `.ps1`, `.sh`, `.app`,
  `.desktop`, `.jar`, …) **non vengono aperti direttamente**: VMail propone di salvarli, perché
  aprirli potrebbe eseguire codice. Aprili solo se ti fidi del mittente.
- I nomi dei file vengono ripuliti (niente percorsi o caratteri non validi), quindi un allegato
  non può scrivere fuori dalla cartella scelta.

**Inviare**

- In composizione premi **Allega** (selezione multipla) oppure **trascina i file** sulla finestra
  di composizione. Ogni allegato si può rimuovere con la ✕.
- Gmail accetta al massimo **25 MB** di allegati per messaggio: VMail lo segnala e non aggiunge i
  file che supererebbero il limite. Per file più grandi condividi un link (es. Google Drive).
- Le cartelle non si possono allegare: comprimile prima in un archivio `.zip`.
- **Inoltra** copia nel nuovo messaggio testo e allegati dell'originale; **Rispondi** non include
  gli allegati (come Gmail).
- Gli allegati di un **invio programmato** vengono conservati in una cartella privata
  (`outbox/`, vedi sotto) fino all'invio o all'annullamento; con «Modifica» tornano nella
  finestra di composizione.

## Posticipa e invio programmato

Gmail non rende disponibili queste due funzioni via IMAP, quindi VMail le gestisce in locale:

- un messaggio **posticipato** viene spostato nell'etichetta Gmail **Posticipati** e, all'ora
  scelta, torna in Posta in arrivo come non letto, con una notifica;
- un **invio programmato** resta nella coda locale e viene spedito all'ora scelta (in caso di
  errore riprova ogni 5 minuti).

VMail deve essere in esecuzione (anche solo nell'area di notifica / barra dei menu) all'ora
scelta; altrimenti agisce al successivo avvio. Per questo su Windows l'installer offre l'avvio
automatico all'accesso; su Linux puoi aggiungere VMail all'avvio automatico dalle impostazioni
del desktop, su macOS in *Impostazioni → Generali → Elementi login*.

## Scorciatoie da tastiera

| Tasto | Azione |
|---|---|
| `F5` | Aggiorna cartelle e messaggi |
| `E` | Archivia i messaggi selezionati |
| `Canc` | Sposta nel Cestino (dal Cestino: elimina definitivamente) |
| `Ctrl`/`Shift` + clic | Selezione multipla |
| Doppio clic su un allegato | Apri l'allegato |

## Dove sono i dati

| | Linux | Windows | macOS |
|---|---|---|---|
| Impostazioni (`settings.json`: nome e indirizzo) | `~/.config/VMail/` (o `$XDG_CONFIG_HOME/VMail/`) | `%APPDATA%\VMail\` | `~/Library/Application Support/VMail/` |
| Stato locale (`state.json`: etichette aperte, posticipati, coda di invio) | stessa cartella | stessa cartella | stessa cartella |
| Allegati degli invii programmati (`outbox/`) | stessa cartella | stessa cartella | stessa cartella |
| Password per le app | KDE Wallet (cartella `VMail`) o Secret Service (`service=VMail`) | Gestione credenziali (`VMail:<indirizzo>`) | Portachiavi (servizio `VMail`) |
| Copie temporanee degli allegati aperti | `/tmp/VMail-<utente>/` | `%TEMP%\VMail-<utente>\` | `$TMPDIR/VMail-<utente>/` |

Le copie temporanee più vecchie di un giorno vengono eliminate automaticamente all'avvio.
Disinstallare VMail non cancella impostazioni né password: per una pulizia completa elimina la
cartella delle impostazioni e usa prima **Esci e dimentica la password**.

## Sicurezza e privacy

- VMail si collega **solo ai server di Google** (`imap.gmail.com`, `smtp.gmail.com`) con TLS.
  Nessun server intermedio, nessuna telemetria.
- La password per le app **non viene mai scritta su file**: è conservata dal portachiavi del
  sistema (KDE Wallet, Secret Service/GNOME Keyring, Gestione credenziali di Windows, Portachiavi
  di macOS). Se nessun portachiavi è disponibile resta solo in memoria fino alla chiusura.
- `state.json`, la cartella `outbox/` e le copie temporanee degli allegati sono leggibili solo
  dal tuo utente (permessi `600`/`700` su Linux e macOS; profilo utente su Windows).
- Una password per le app si può revocare in qualsiasi momento da
  <https://myaccount.google.com/apppasswords>.

## Compilare dai sorgenti

Serve il [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```bash
git clone https://github.com/dariopacifici/VMail.git
cd VMail
dotnet run --project src/VMail     # avvia in modalità sviluppo
dotnet test VMail.sln              # esegue i test
```

**Installare dai sorgenti (senza creare pacchetti)**

- Linux: `./packaging/install.sh` (usa il runtime .NET installato) e `./packaging/uninstall.sh`.
- Windows (PowerShell):
  `powershell -ExecutionPolicy Bypass -File packaging\windows\install.ps1 [-Desktop] [-Autostart]`
  installa in `%LOCALAPPDATA%\Programs\VMail` con collegamento nel menu Start;
  `packaging\windows\uninstall.ps1` lo rimuove.
- macOS: `packaging/macos/build-app.sh` crea `dist/VMail.app`, da copiare in Applicazioni.

In VS Code sono incluse le configurazioni di avvio e debug (`.vscode/`).

## Creare i pacchetti

Tutti gli script scrivono in `dist/` e accettano architettura e versione (predefinita: quella del
`.csproj`). I pacchetti sono *self-contained* (includono il runtime .NET).

| Pacchetto | Comando | Dove eseguirlo |
|---|---|---|
| `.deb` + `.tar.gz` | `packaging/linux/build-packages.sh linux-x64 1.1.0` | Linux (serve `dpkg-deb`) |
| Installer `.exe` + `.zip` | `powershell -File packaging\windows\build.ps1 -Arch x64 -Version 1.1.0` | Windows con [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`); senza Inno Setup crea solo lo zip |
| `.app` + `.dmg` | `packaging/macos/build-app.sh osx-arm64 1.1.0` | macOS (su Linux crea solo `.app.tar.gz`) |

Architetture: `linux-x64`, `linux-arm64`, `x64`/`arm64` per Windows, `osx-arm64`, `osx-x64`.

Su macOS il bundle viene firmato *ad-hoc*. Con un certificato Apple Developer:
`CODESIGN_IDENTITY="Developer ID Application: Nome (TEAMID)" packaging/macos/build-app.sh`,
poi notarizza il `.dmg` con `xcrun notarytool submit … --wait` e `xcrun stapler staple`.

Le icone `packaging/vmail.ico` e `packaging/vmail.icns` sono generate dai PNG con ImageMagick e
`python3 packaging/tools/make-icns.py`.

## Pubblicare una release

Il workflow [`.github/workflows/release.yml`](.github/workflows/release.yml) compila tutti i
pacchetti su runner Linux, Windows e macOS e li allega a una GitHub Release:

```bash
git tag v1.1.0
git push origin v1.1.0
```

Il workflow [`ci.yml`](.github/workflows/ci.yml) esegue i test sui tre sistemi a ogni push e pull
request.

## Struttura del progetto

```
src/VMail/
  Models/          modelli (cartelle, messaggi, allegati)
  Services/        Gmail (MailService), portachiavi per OS, percorsi, notifiche, outbox
  ViewModels/      MainWindowViewModel (+ Actions, Labels, Scheduling, Attachments)
  Views/           finestra principale, splash, selettori file
packaging/
  install.sh, uninstall.sh   installazione Linux per utente
  linux/                      .deb e .tar.gz
  windows/                    installer Inno Setup, build.ps1, install/uninstall.ps1
  macos/                      VMail.app, Info.plist, .dmg
  tools/                      generazione icone
tests/VMail.Tests/  test xUnit
```

| Componente | Linux | Windows | macOS |
|---|---|---|---|
| Portachiavi | `KWalletCredentialStore` → `SecretToolCredentialStore` | `WindowsCredentialStore` | `MacKeychainCredentialStore` |
| Notifiche | `notify-send` | toast (WinRT via PowerShell) | `osascript` |
| Apertura file/link | `xdg-open` | shell di Windows | `open` |
| Istanza unica | socket Unix in `$XDG_RUNTIME_DIR` | socket Unix in `%TEMP%` | socket Unix in `$TMPDIR` |

## Risoluzione dei problemi

| Problema | Soluzione |
|---|---|
| «Google ha rifiutato l'accesso» | Usa una password per le app (non quella dell'account), con verifica in due passaggi attiva e IMAP abilitato in Gmail. |
| Chiede la password a ogni avvio | Nessun portachiavi disponibile. Linux non-KDE: installa `libsecret-tools` e GNOME Keyring/KeePassXC. macOS: consenti l'accesso al Portachiavi. |
| Nessuna notifica | Linux: installa `libnotify-bin`. Windows: controlla *Impostazioni → Sistema → Notifiche*. macOS: consenti le notifiche di Script Editor. |
| Chiudendo la finestra VMail si chiude | Il desktop non ha un'area di notifica (es. GNOME senza estensione AppIndicator). |
| «Allegato non aggiunto: limite di 25 MB» | Limite di Gmail: invia i file grandi come link di Google Drive. |
| Un allegato non si apre | Manca un'applicazione associata a quel tipo di file: usa **Salva** e aprilo a mano. Gli eseguibili vengono solo salvati, per sicurezza. |
| macOS: «VMail è danneggiato» o «sviluppatore non identificato» | `xattr -dr com.apple.quarantine /Applications/VMail.app`, oppure *Privacy e sicurezza → Apri comunque*. |
| Windows SmartScreen blocca l'installer | **Ulteriori informazioni → Esegui comunque**. |

## Limiti noti

- Solo account `@gmail.com` / `@googlemail.com` (Google Workspace con dominio proprio non ancora
  supportato) con password per le app; OAuth non è ancora implementato.
- Il corpo dei messaggi è mostrato come testo (l'HTML viene convertito); le immagini inline
  compaiono tra gli allegati.
- Vengono caricati gli ultimi 150 messaggi per cartella e la ricerca agisce su quelli.
- Posticipa e invio programmato richiedono che VMail sia in esecuzione all'ora scelta.

---

<p align="center"><sub>VMail — by _dpDev</sub></p>
