# Teams Control

*[Deutsche Version](README.md)*

A plugin in the **Stream Deck plugin format** that controls the new Microsoft Teams on Windows: microphone, camera, raise hand, reactions, chat emojis, leave, answer and bring Teams to the front. It works while Teams is in the background.

Developed for [BullDeck](https://github.com/bullworks-at/bulldeck). Because it uses the standard Stream Deck plugin protocol, it should also run in OpenDeck and the Elgato Stream Deck app, but so far it has only been tested with BullDeck.

> Teams Control is not affiliated with, endorsed or sponsored by Microsoft. "Microsoft Teams" is a trademark of Microsoft Corporation.

## Actions

| Action | Behaviour |
|---|---|
| Microphone on/off | Red = microphone on, green = muted, shown with the Teams status icon |
| Camera on/off | Red = camera on, green = off |
| Raise/lower hand | Optional: inserts an emoji instead while the cursor is in a Teams chat |
| Reaction | Like, love, applause, laugh or wow in a meeting; optional emoji for the chat input |
| Emoji (chat) | Inserts an emoji into the chat input: pick from all smileys or type your own; only visible while the cursor is in a chat |
| Leave | Hangs up |
| Bring Teams to front | |
| Answer / hang up | Green: brings Teams to the front and presses the answer shortcut. Red during a call: one press hangs up |
| Share screen | Opens the share menu in a meeting (choose screen or window); while sharing, a press stops it |
| Pop out | Opens shared content or the meeting in its own window; optionally maximized in full screen right away |
| Take control | Takes control of a shared screen, or gives it back |
| Annotate | Starts or stops annotation on a running share |

By default the meeting keys are only shown during a meeting or call, or while the cursor is in a Teams chat; otherwise they stay black and do nothing. Each key's settings page can switch this to *always*.

The action names and settings pages are currently in German.

## How it works

Microsoft retired the local Teams third-party API on 30 June 2026 (MC1266901). Teams Control therefore uses **Windows UI Automation**: it finds the buttons of the meeting toolbar, clicks them without stealing the focus and reads their state from the button names (German and English Teams). Without a meeting toolbar it falls back to the Teams keyboard shortcuts.

A Teams update can rename buttons. To check what the plugin sees, run this during a meeting:

```
TeamsControl.exe probe --menu
```

The result is written to `teams-probe.log` next to the program. For share, pop out, take control and annotate the plugin also looks for the buttons by their label; `TeamsControl.exe probe --buttons` lists all buttons with label and AutomationId.

## Install

Download `TeamsControl-<version>.streamDeckPlugin` from the [releases](https://github.com/bullworks-at/BullDeck-teams-control/releases) and drop it onto the BullDeck window (or double-click it with the Stream Deck app installed).

Requirements: Windows 10/11, .NET 10 runtime or newer (`winget install Microsoft.DotNet.Runtime.10`), the new Microsoft Teams.

## Build and test

```
dotnet publish TeamsControl.csproj -c Release -o out/com.github.bullworks-at.teamscontrol.sdPlugin
dotnet test tests/TeamsControl.Tests/TeamsControl.Tests.csproj
```

`test.bat` runs the tests. They check how the labels of the Teams buttons (German and English) are recognised, how the keys look and when they are visible depending on the Teams state, as well as the emoji images and the fallback shortcuts. GitHub also runs the tests before building the package.

Zip the folder `out/com.github.bullworks-at.teamscontrol.sdPlugin` (the folder itself, not only its contents) and rename the zip to `TeamsControl-<version>.streamDeckPlugin`. `pack.ps1` does both steps. Publishing a release on GitHub builds the package and attaches it to the release.

## License

PolyForm Strict 1.0.0 – see [LICENSE](LICENSE), © 2026 bullworks-at. Noncommercial use is permitted; modifying and redistributing are not. Third-party parts – Microsoft Fluent Emoji, Fluent UI System Icons, and the approach of [danswett/streamdeck-teams-control](https://github.com/danswett/streamdeck-teams-control) – are listed with their licenses in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
