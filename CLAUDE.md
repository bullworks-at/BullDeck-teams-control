# Teams Control (BullDeck-Plugin)

Plugin im Stream-Deck-Format: steuert Microsoft Teams (neues Teams, Firmenkonto) über **UI Automation**.
Kennung `com.github.bullworks-at.teamscontrol`. Allgemeine Regeln: siehe `..\..\CLAUDE.md`.

- Die lokale Teams-API ist seit 30.06.2026 abgeschaltet – deshalb UI Automation (Schaltflächen im Teams-Fenster suchen und auslösen).
- Aktionen: Teams nach vorne, Abheben, Mikrofon, Kamera, Emoji, Hand heben, Reaktion, Auflegen, Bildschirm freigeben (Freigabe-Menü), Ausklappen (optional maximiert + Vollbild), Steuerung übernehmen (Take Control), Kommentieren (Annotation).
- Freigeben/Ausklappen/Steuerung/Kommentieren: Knöpfe per AutomationId oder Beschriftung (Regex in `TeamsClient.cs`, deutsch/englisch). Beschriftungen nicht verifiziert – bei Problemen `TeamsControl.exe probe --buttons` in einem Meeting mit Freigabe ausführen und die Muster anpassen.
- `src/`: `TeamsPlugin.cs` (Protokoll, Tasten), `TeamsClient.cs`/`TeamsUia.cs`/`Uia.cs` (Teams per UI Automation), `WindowFocus.cs`, `Input.cs`, `Log.cs`.
- Nach Teams-Updates ändern sich oft Namen/Strukturen der Schaltflächen: in einem Meeting `teams-probe.bat` in `BullDeck-Projekte` (eine Ebene über den Repos) starten; Ergebnis in `bin\plugins\com.github.bullworks-at.teamscontrol.sdPlugin\teams-probe.log`.
- Fremdmaterial ist in `THIRD-PARTY-NOTICES.txt` vermerkt.
- Bauen: `pack.ps1` (Paket) oder über `bulldeck\build.bat`.
- Tests: `tests/TeamsControl.Tests` (`test.bat`) – Erkennung der Knopf-Beschriftungen, Aussehen/Sichtbarkeit der Tasten je Teams-Zustand (`TeamsPlugin.TeamsView`), Emoji-Dateinamen, Tastennamen. Die UI-Automation selbst ist nicht automatisch getestet (dafür `teams-probe.bat`).
- Hochladen und Release: `push.bat` eine Ebene höher in `BullDeck-Projekte` (für alle Repos gemeinsam; Beschreibung in `BullDeck\CLAUDE.md`). Im Repo selbst gibt es keine `push.bat`.
