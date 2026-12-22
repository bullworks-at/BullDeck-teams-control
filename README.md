# Teams Control

*[English version](README.en.md)*

Ein Plugin im **Stream-Deck-Plugin-Format**, das das neue Microsoft Teams unter Windows steuert: Mikrofon, Kamera, Hand heben, Reaktionen, Chat-Emojis, Abheben, Auflegen, Teams nach vorne holen, Bildschirm freigeben, Ausklappen, Steuerung übernehmen und Kommentieren. Es funktioniert auch, während Teams im Hintergrund ist.

**Läuft nur unter Windows** (10/11).

Entwickelt für [BullDeck](https://github.com/bullworks-at/bulldeck). Da es das übliche Stream-Deck-Plugin-Protokoll verwendet, sollte es auch in OpenDeck und der Stream-Deck-App von Elgato laufen; getestet ist es bisher nur mit BullDeck.

> Teams Control steht in keiner Verbindung zu Microsoft und wird von Microsoft weder unterstützt noch gesponsert. „Microsoft Teams“ ist eine Marke der Microsoft Corporation.

## Aktionen

| Aktion | Verhalten |
|---|---|
| Mikrofon ein/aus | Rot = Mikrofon an, Grün = stumm, mit dem Status-Symbol von Teams |
| Kamera ein/aus | Rot = Kamera an, Grün = aus |
| Hand heben/senken | Optional: fügt stattdessen ein Emoji ein, solange der Cursor in einem Teams-Chat steht |
| Reaktion | Gefällt mir, Herz, Applaus, Lachen oder Wow im Meeting; optional ein Emoji für die Chat-Eingabe |
| Emoji (Chat) | Fügt ein Emoji in die Chat-Eingabe ein: Auswahl aus allen Smileys oder ein eigenes eintippen; nur sichtbar, solange der Cursor in einem Chat steht |
| Auflegen | Beendet das Gespräch |
| Teams nach vorne | |
| Abheben / Auflegen | Grün: holt Teams nach vorne und drückt die Tastenkombination zum Abheben. Im Gespräch rot: ein Druck legt auf |
| Bildschirm freigeben | Öffnet im Meeting das Freigabe-Menü (Bildschirm oder Fenster wählen); während einer Freigabe beendet ein Druck sie |
| Ausklappen | Öffnet geteilte Inhalte bzw. das Meeting in einem eigenen Fenster; einstellbar gleich maximiert im Vollbild |
| Steuerung übernehmen | „Take Control“: Steuerung eines freigegebenen Bildschirms übernehmen bzw. wieder abgeben |
| Kommentieren | „Annotation“: Kommentieren auf einer laufenden Freigabe starten bzw. beenden |

Standardmäßig werden die Meeting-Tasten nur während eines Meetings oder Anrufs angezeigt oder solange der Cursor in einem Teams-Chat steht; sonst bleiben sie schwarz und tun nichts. In den Einstellungen jeder Taste lässt sich das auf *immer* umstellen.

## Funktionsweise

Microsoft hat die lokale Drittanbieter-Schnittstelle von Teams am 30. Juni 2026 abgeschaltet (MC1266901). Teams Control verwendet deshalb **Windows UI Automation**: Es findet die Schaltflächen der Meeting-Leiste, klickt sie an, ohne den Fokus zu stehlen, und liest ihren Zustand aus den Namen der Schaltflächen (deutsches und englisches Teams). Ohne Meeting-Leiste weicht es auf die Tastenkombinationen von Teams aus.

Ein Teams-Update kann Schaltflächen umbenennen. Um zu prüfen, was das Plugin sieht, während eines Meetings Folgendes ausführen:

```
TeamsControl.exe probe --menu
```

Das Ergebnis steht in `teams-probe.log` neben dem Programm. Für Freigeben, Ausklappen, Steuerung und Kommentieren sucht das Plugin die Schaltflächen auch nach ihrer Beschriftung; `TeamsControl.exe probe --buttons` listet alle Schaltflächen mit Beschriftung und AutomationId auf.

## Installieren

- **Mit dem BullDeck-Setup:** [BullDeck-Setup.exe](https://github.com/bullworks-at/bulldeck/releases/latest/download/BullDeck-Setup.exe) ausführen und „Teams Control“ in der Plugin-Liste anhaken. Ist BullDeck schon installiert, das Setup einfach nochmal ausführen; das bringt auch die Plugins auf den neuesten Stand.
- **Von Hand:** `TeamsControl-<version>.streamDeckPlugin` unter [Releases](https://github.com/bullworks-at/BullDeck-teams-control/releases) herunterladen und ins BullDeck-Fenster ziehen. Bei installierter Stream-Deck-App genügt ein Doppelklick.

Voraussetzungen: Windows 10/11, .NET 10 Runtime oder neuer (bringt das BullDeck-Setup mit), das neue Microsoft Teams.

## Bauen und testen

```
dotnet publish TeamsControl.csproj -c Release -o out/com.github.bullworks-at.teamscontrol.sdPlugin
dotnet test tests/TeamsControl.Tests/TeamsControl.Tests.csproj
```

- `pack.ps1` baut und verpackt das Plugin als `.streamDeckPlugin`, `test.bat` führt die Tests aus.
- Liegt dieses Repository neben BullDeck (`..\BullDeck-teams-control`), baut `build.bat` von BullDeck das Plugin gleich mit.
- Für jedes veröffentlichte Release laufen auf GitHub die Tests, und das Paket wird angehängt.

Die Tests prüfen, wie die Beschriftungen der Teams-Knöpfe (deutsch und englisch) erkannt werden, wie die Tasten je nach Teams-Zustand aussehen und wann sie sichtbar sind, sowie die Emoji-Bilder und die Ersatz-Tastenkürzel. Die UI Automation selbst lässt sich nur im laufenden Meeting prüfen, mit `TeamsControl.exe probe --menu` (siehe oben).

## Datenschutz

Das Plugin **sammelt keine Daten**, enthält keine Statistik oder Telemetrie und **überträgt nichts** – weder an mich (den Entwickler, bullworks-at) noch an irgendeinen anderen Web-Dienst. Es bedient nur die Schaltflächen von Teams auf deinem PC.

## Lizenz

PolyForm Strict 1.0.0 – siehe [LICENSE](LICENSE), © 2026 bullworks-at. Nutzung für nicht-kommerzielle Zwecke erlaubt; Verändern und Weitergeben nicht. Teile von Dritten – Microsoft Fluent Emoji, Fluent UI System Icons und der Ansatz von [danswett/streamdeck-teams-control](https://github.com/danswett/streamdeck-teams-control) – sind mit ihren Lizenzen in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) aufgeführt.
