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
    /// <summary>Zugriff auf die Teams-Oberfläche – unter Windows TeamsUia, in Tests ein Ersatz.</summary>
    public interface IBackend
    {
        bool TeamsRunning();
        string? ReadName(string automationId);
        bool Press(string automationId);
        bool PressMenuItem(string menuId, string itemId);
        /// <summary>Teams vorne und Cursor im Chat-Eingabefeld?</summary>
        bool ChatFocused();
    }

    public static Func<IBackend> CreateBackend = () =>
        OperatingSystem.IsWindows() ? new TeamsUia() : throw new PlatformNotSupportedException("Teams-Steuerung gibt es nur unter Windows");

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

    readonly BlockingCollection<Action> _queue = new();
    readonly CancellationTokenSource _stop = new();
    Thread? _thread;
    IBackend? _backend;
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
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    void Loop()
    {
        try { _backend = CreateBackend(); }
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
        var b = _backend ??= CreateBackend();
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
        var b = _backend ??= CreateBackend();
        try
        {
            var running = b.TeamsRunning();
            string? mic = running ? b.ReadName(Mic) : null;
            string? cam = mic != null ? b.ReadName(Video) : null;

            TeamsStatus st; bool? muted = IsMuted, video = IsVideoOn;
            if (mic != null)
            {
                st = TeamsStatus.InMeeting;
                muted = Muted.IsMatch(mic) ? true : Unmuted.IsMatch(mic) ? false : null;
                video = cam == null ? null : CamOn.IsMatch(cam) ? true : CamOff.IsMatch(cam) ? false : null;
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
                        if (!Reactions.TryGetValue(type, out var id)) { Log.Error($"Unbekannte Reaktion: {type}"); break; }
                        _holdUntil = Environment.TickCount64 + 4000;
                        ok = b.PressMenuItem(ReactMenu, id);
                        break;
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
