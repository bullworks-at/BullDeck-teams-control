using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace TeamsControl;

public enum TeamsStatus { NotRunning, Running, InMeeting }

/// <summary>
/// Teams-Steuerung und -Zustand über die Teams-Oberfläche (UI Automation).
/// Die frühere lokale Teams-API gibt es seit 30.06.2026 nicht mehr (Microsoft MC1266901).
/// Der Zustand wird aus der Beschriftung der Knöpfe gelesen; die beschreibt die Aktion,
/// ist also das Gegenteil des Zustands („Stummschaltung aufheben“ = gerade stumm).
/// </summary>
public sealed class TeamsClient : IDisposable
{
    // Kennungen und Muster nach danswett/streamdeck-teams-control (MIT), deutsch + englisch.
    const string Mic = "microphone-button", Video = "video-button", ReactMenu = "reaction-menu-button";
    static readonly Regex Muted = new(@"stummschaltung\b.*\baufheben|mikrofon\s+(wieder\s+)?(aktivieren|einschalten)|^\s*unmute\b", RegexOptions.IgnoreCase);
    static readonly Regex Unmuted = new(@"stumm\s*schalten|mikrofon\s+(deaktivieren|ausschalten)|^\s*mute\b", RegexOptions.IgnoreCase);
    static readonly Regex CamOn = new(@"(kamera|video)\s+(aus|deaktivieren)|camera\s+off", RegexOptions.IgnoreCase);
    static readonly Regex CamOff = new(@"(kamera|video)\s+(ein|aktivieren)|camera\s+on", RegexOptions.IgnoreCase);

    static readonly Dictionary<string, string> Reactions = new()
    {
        ["like"] = "like-button", ["love"] = "heart-button", ["heart"] = "heart-button",
        ["applause"] = "applause-button", ["laugh"] = "laugh-button", ["wow"] = "surprised-button",
        ["surprised"] = "surprised-button",
    };

    // Knöpfe für Freigabe usw.: AutomationIds sind nicht bekannt bzw. ändern sich, deshalb
    // zusätzlich per Beschriftung (deutsch/englisch). Mit „TeamsControl.exe probe --buttons“ prüfen.
    internal static readonly string[] ShareIds = ["share-button", "screenshare-button", "share-tray-button"];
    internal static readonly Regex ShareNames = new(@"^\s*(inhalte\s+)?(freigeben|teilen)\b|^\s*share\b|bildschirm\s*(freigeben|teilen)|freigabe\s+beenden|stop\s+(sharing|presenting)|präsentieren\s+beenden", RegexOptions.IgnoreCase);
    internal static readonly Regex PopOutNames = new(@"ausklappen|ausdocken|pop\s*-?\s*out|in\s+(einem\s+)?neue[mn]\s+fenster|open\s+in\s+(a\s+)?new\s+window", RegexOptions.IgnoreCase);
    internal static readonly Regex FullScreenNames = new(@"^\s*vollbild|full\s*screen", RegexOptions.IgnoreCase);
    internal static readonly Regex ControlNames = new(@"steuerung\s+(übernehmen|anfordern|freigeben|zurückgeben|abgeben|beenden)|(take|request|release|give|stop)\s+(back\s+)?control", RegexOptions.IgnoreCase);
    internal static readonly Regex AnnotateNames = new(@"anmerkung|annotation|annotate|kommentieren|kommentar\s+(starten|beenden)", RegexOptions.IgnoreCase);

    /// <summary>Mikro-Knopf-Beschriftung → stumm? (true/false, null = nicht erkannt)</summary>
    internal static bool? ParseMuted(string? label) =>
        label == null ? null : Muted.IsMatch(label) ? true : Unmuted.IsMatch(label) ? false : null;

    /// <summary>Kamera-Knopf-Beschriftung → Kamera an? (true/false, null = nicht erkannt)</summary>
    internal static bool? ParseVideoOn(string? label) =>
        label == null ? null : CamOn.IsMatch(label) ? true : CamOff.IsMatch(label) ? false : null;

    /// <summary>Reaktion ("like", "love", …) → AutomationId des Menüeintrags, null = unbekannt.</summary>
    internal static string? ReactionButton(string type) => Reactions.TryGetValue(type, out var id) ? id : null;

    readonly BlockingCollection<Action> _queue = new();
    readonly CancellationTokenSource _stop = new();
    Thread? _thread;
    TeamsUia? _backend;         // Zugriff auf die Teams-Oberfläche
    long _holdUntil;            // Menü offen → Leiste kurz unsichtbar, Zustand halten
    long _nextPoll, _nextChat;
    string? _lastLog;

    public TeamsStatus Status { get; private set; } = TeamsStatus.NotRunning;
    public bool InMeeting => Status == TeamsStatus.InMeeting;
    public bool? IsMuted { get; private set; }
    public bool? IsVideoOn { get; private set; }
    public bool ChatActive { get; private set; }
    public event Action? StateChanged;

    public TeamsClient(string _ = "") { }

    public void Start()
    {
        // UI Automation verlangt einen MTA-Thread; alle Zugriffe laufen hier nacheinander.
        _thread = new Thread(Loop) { IsBackground = true, Name = "teams-uia" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    void Loop()
    {
        try { _backend = new TeamsUia(); }
        catch (Exception e) { Log.Error("Teams-Steuerung nicht verfügbar: " + e.Message); return; }
        while (!_stop.IsCancellationRequested)
        {
            int wait = (int)Math.Max(0, Math.Min(_nextPoll, _nextChat) - Environment.TickCount64);
            try
            {
                if (_queue.TryTake(out var job, wait, _stop.Token)) { job(); continue; }
            }
            catch (OperationCanceledException) { return; }
            var now = Environment.TickCount64;
            if (now >= _nextChat) PollChat();
            if (now >= _nextPoll) PollNow();
        }
    }

    /// <summary>Chat-Fokus prüfen – häufig (0,4 s), damit die Emojis gleich nach dem Klick erscheinen.</summary>
    public void PollChat()
    {
        var b = _backend ??= new TeamsUia();
        bool chat = false;
        try { chat = b.ChatFocused(); } catch (Exception e) { Log.Debug("Chat-Abfrage: " + e.Message); }
        _nextChat = Environment.TickCount64 + 400;
        if (chat == ChatActive) return;
        ChatActive = chat;
        Log.Info(chat ? "Teams: Chat-Eingabe aktiv" : "Teams: Chat-Eingabe verlassen");
        StateChanged?.Invoke();
    }

    /// <summary>Zustand aus der Teams-Oberfläche lesen (öffentlich für Tests).</summary>
    public void PollNow()
    {
        var b = _backend ??= new TeamsUia();
        try
        {
            var running = b.TeamsRunning();
            string? mic = running ? b.ReadName(Mic) : null;
            string? cam = mic != null ? b.ReadName(Video) : null;

            TeamsStatus st; bool? muted = IsMuted, video = IsVideoOn;
            if (mic != null)
            {
                st = TeamsStatus.InMeeting;
                muted = ParseMuted(mic);
                video = ParseVideoOn(cam);
            }
            else if (running && Environment.TickCount64 < _holdUntil) st = Status;   // Menü verdeckt die Leiste
            else { st = running ? TeamsStatus.Running : TeamsStatus.NotRunning; muted = video = null; }

            var msg = st == TeamsStatus.InMeeting ? $"Teams: im Meeting, Mikro {(muted == true ? "aus" : muted == false ? "ein" : "?")}, Kamera {(video == true ? "ein" : video == false ? "aus" : "?")}"
                    : st == TeamsStatus.Running ? "Teams: kein Meeting" : "Teams: läuft nicht";
            if (msg != _lastLog) { Log.Info(msg); _lastLog = msg; }
            if (mic != null && muted == null) Log.Debug($"Teams: Mikro-Beschriftung nicht erkannt: \"{mic}\"");

            if (st != Status || muted != IsMuted || video != IsVideoOn)
            {
                Status = st; IsMuted = muted; IsVideoOn = video;
                StateChanged?.Invoke();
            }
        }
        catch (Exception e) { Log.Debug("Teams-Abfrage: " + e.Message); }
        // Im Meeting öfter nachsehen, sonst sparsam
        _nextPoll = Environment.TickCount64 + (Status == TeamsStatus.InMeeting ? 1000 : 3000);
    }

    /// <summary>
    /// Befehl ausführen: "toggle-mute", "toggle-video", "toggle-hand", "leave-call",
    /// "share" (Freigabe-Menü), "popout" ({"fullscreen": true|false}), "take-control", "annotate",
    /// "send-reaction" mit {"type": "like"|"love"|"applause"|"laugh"|"wow"}.
    /// false = kein Meeting gefunden / Knopf fehlt (dann greift ggf. das Ersatz-Tastenkürzel).
    /// </summary>
    public Task<bool> Send(string action, JsonObject? parameters = null)
    {
        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_thread == null) { tcs.SetResult(false); return tcs.Task; }
        _queue.Add(() =>
        {
            bool ok = false;
            var b = _backend!;
            try
            {
                var sw = Stopwatch.StartNew();
                switch (action)
                {
                    case "toggle-mute": ok = b.Press(Mic); break;
                    case "toggle-video": ok = b.Press(Video); break;
                    case "leave-call": ok = b.Press("hangup-button"); break;
                    case "toggle-hand":
                        _holdUntil = Environment.TickCount64 + 4000;
                        ok = b.PressMenuItem(ReactMenu, "raisehands-button");
                        break;
                    case "send-reaction":
                        var type = (string?)parameters?["type"] ?? "like";
                        if (ReactionButton(type) is not { } id) { Log.Error($"Unbekannte Reaktion: {type}"); break; }
                        _holdUntil = Environment.TickCount64 + 4000;
                        ok = b.PressMenuItem(ReactMenu, id);
                        break;
                    case "share": ok = b.PressButton(ShareIds, ShareNames); break;
                    case "take-control": ok = b.PressButton([], ControlNames); break;
                    case "annotate": ok = b.PressButton([], AnnotateNames); break;
                    case "popout":
                    {
                        var before = b.WindowSet();
                        ok = b.PressButton([], PopOutNames);
                        if (!ok || (bool?)parameters?["fullscreen"] == false) break;
                        // Das neue Fenster abwarten, dann maximieren und Vollbild versuchen
                        for (int i = 0; i < 30; i++)
                        {
                            Thread.Sleep(200);
                            var neu = b.WindowSet().Where(w => !before.Contains(w)).ToList();
                            if (neu.Count > 0) { b.Fullscreen(neu[^1], FullScreenNames); break; }
                        }
                        break;
                    }
                    default: Log.Error($"Unbekannter Teams-Befehl: {action}"); break;
                }
                Log.Info($"Teams {action}: {(ok ? "ok" : "nicht möglich (kein Meeting?)")} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (Exception e) { Log.Error($"Teams {action}: {e.Message}"); }
            _nextPoll = Environment.TickCount64 + 300;   // neuen Zustand bald anzeigen
            tcs.SetResult(ok);
        });
        return tcs.Task;
    }

    /// <summary>Zustandsquellen für Tasten: true/false, oder null wenn unbekannt / kein Meeting.</summary>
    public bool? State(string name) => name == "chat" ? ChatActive : !InMeeting ? null : name switch
    {
        "mic" => IsMuted is { } m ? !m : null,
        "camera" => IsVideoOn,
        "meeting" => true,
        _ => null,
    };

    public void Dispose()
    {
        _stop.Cancel();
        _thread?.Join(2000);
    }
}
