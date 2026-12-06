using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace TeamsControl;

/// <summary>
/// Teams-Plugin im Stream-Deck/OpenDeck-Format (läuft unter BullDeck, aber grundsätzlich auch unter Stream Deck/OpenDeck).
/// Start: TeamsControl.exe -port P -pluginUUID U -registerEvent registerPlugin -info {...}
///        TeamsControl.exe probe [--menu]   → prüft, ob die Teams-Knöpfe gefunden werden (teams-probe.log)
/// </summary>
public static class TeamsPlugin
{
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);

    sealed class Ctx { public required string Action; public JsonObject Settings = new(); public string? Image, Title; }

    static readonly Dictionary<string, Ctx> Contexts = new();
    static readonly object Lock = new();
    static ClientWebSocket? _ws;
    static readonly SemaphoreSlim SendLock = new(1, 1);
    static TeamsClient _teams = null!;
    static string _dir = AppContext.BaseDirectory;
    static readonly Dictionary<string, string> ImageCache = new();

    // Für Tests austauschbar (unter Linux gibt es kein SendInput)
    public static Action<string> Combo = Input.Combo;
    public static Action<string> TypeText = Input.Type;
    public static Func<string[], string?, bool> Focus = WindowFocus.Activate;
    public static Action<string> Launch = u => Process.Start(new ProcessStartInfo(u) { UseShellExecute = true });

    const string P = "com.github.bullworks-at.teamscontrol.";
    static readonly Dictionary<string, string> EmojiImages = new()
    {
        ["👍"] = "like", ["❤️"] = "love", ["❤"] = "love", ["😂"] = "joy", ["😊"] = "smile", ["😮"] = "wow",
        ["😢"] = "cry", ["🙏"] = "pray", ["🎉"] = "party", ["😆"] = "laugh", ["👏"] = "applause",
    };
    static readonly HashSet<string> Reactions = ["like", "love", "applause", "laugh", "wow"];

    public static int Main(string[] args)
    {
        if (OperatingSystem.IsWindows()) { try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { } }
        if (Environment.GetEnvironmentVariable("TEAMSCONTROL_FAKE") is { Length: > 0 } fake) FakeTeams.Install(fake);
        if (args.Length > 0 && args[0] == "probe") return Probe(args.Contains("--menu"));

        string Arg(string n) { int i = Array.IndexOf(args, n); return i >= 0 && i + 1 < args.Length ? args[i + 1] : throw new ArgumentException($"{n} fehlt"); }
        var port = int.Parse(Arg("-port"));
        var uuid = Arg("-pluginUUID");
        var reg = Arg("-registerEvent");

        _teams = new TeamsClient();
        _teams.StateChanged += () => { lock (Lock) foreach (var c in Contexts.Keys.ToList()) Update(c); };
        _teams.Start();

        _ws = new ClientWebSocket();
        _ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}"), default).GetAwaiter().GetResult();
        Send(new JsonObject { ["event"] = reg, ["uuid"] = uuid });
        Log.Info("Teams-Plugin verbunden");

        var buf = new byte[1 << 16];
        while (_ws.State == WebSocketState.Open)
        {
            var ms = new MemoryStream();
            WebSocketReceiveResult r;
            try
            {
                do { r = _ws.ReceiveAsync(buf, default).GetAwaiter().GetResult(); ms.Write(buf, 0, r.Count); }
                while (!r.EndOfMessage && r.MessageType != WebSocketMessageType.Close);
            }
            catch (WebSocketException) { break; }
            if (r.MessageType == WebSocketMessageType.Close) break;
            try { Handle(JsonNode.Parse(Encoding.UTF8.GetString(ms.ToArray()))!.AsObject()); }
            catch (Exception e) { Log.Error("Nachricht: " + e.Message); }
        }
        _teams.Dispose();
        return 0;
    }

    static void Send(JsonObject m)
    {
        var ws = _ws;
        if (ws?.State != WebSocketState.Open) return;
        SendLock.Wait();
        try { ws.SendAsync(Encoding.UTF8.GetBytes(m.ToJsonString()), WebSocketMessageType.Text, true, default).GetAwaiter().GetResult(); }
        catch (Exception) { }
        finally { SendLock.Release(); }
    }

    static void Handle(JsonObject m)
    {
        var ev = (string?)m["event"]; var ctx = (string?)m["context"]; var action = (string?)m["action"];
        var settings = m["payload"]?["settings"] as JsonObject;
        lock (Lock)
            switch (ev)
            {
                case "willAppear":
                    Contexts[ctx!] = new Ctx { Action = action!, Settings = (JsonObject?)settings?.DeepClone() ?? new JsonObject() };
                    Update(ctx!);
                    break;
                case "willDisappear":
                    Contexts.Remove(ctx!);
                    break;
                case "didReceiveSettings":
                    if (Contexts.TryGetValue(ctx!, out var c)) { c.Settings = (JsonObject?)settings?.DeepClone() ?? new JsonObject(); Update(ctx!); }
                    break;
                case "keyDown":
                    if (Contexts.TryGetValue(ctx!, out var k)) { var a = k.Action; var s = (JsonObject)k.Settings.DeepClone(); Task.Run(() => Press(a, s)); }
                    break;
            }
    }

    // ------------------------------------------------------------------ Aussehen

    static string? S(JsonObject s, string k) => s[k] is JsonValue v && v.TryGetValue<string>(out var x) && x.Length > 0 ? x : null;

    /// <summary>Soll die Taste gerade sichtbar sein?</summary>
    static bool Visible(string action, JsonObject s)
    {
        if (action is P + "focus" or P + "answer") return true;
        if (S(s, "visibility") == "always") return true;
        bool meeting = _teams.InMeeting, chat = _teams.ChatActive;
        return action switch
        {
            P + "emoji" => chat,
            P + "reaction" or P + "hand" => meeting || (chat && S(s, "emoji") != null) || (action == P + "hand" && chat),
            _ => meeting || chat,
        };
    }

    /// <summary>Bild (Datei in imgs) und Titel je nach Teams-Zustand.</summary>
    static (string image, string? title) Look(string action, JsonObject s)
    {
        if (!Visible(action, s)) return ("blank", "");
        bool chat = _teams.ChatActive;
        string EmojiImg(string? e) => e != null && EmojiImages.TryGetValue(e, out var n) ? "emoji_" + n : "focus";
        return action switch
        {
            P + "mute" => (_teams.IsMuted switch { true => "mute_off", false when _teams.InMeeting => "mute_on", _ => "mute_idle" }, ""),
            P + "camera" => (_teams.IsVideoOn switch { true => "camera_on", false when _teams.InMeeting => "camera_off", _ => "camera_idle" }, ""),
            P + "reaction" or P + "hand" when chat && S(s, "emoji") is { } e => (EmojiImg(e), EmojiImages.ContainsKey(e) ? "" : e),
            P + "hand" => ("hand", "Hand"),
            P + "reaction" => ("reaction_" + (Reactions.Contains(S(s, "reaction") ?? "") ? S(s, "reaction") : "like"), ""),
            P + "emoji" => (EmojiImg(S(s, "emoji") ?? "🙂"), EmojiImages.ContainsKey(S(s, "emoji") ?? "🙂") ? "" : S(s, "emoji") ?? "🙂"),
            P + "leave" => ("leave", "Auflegen"),
            P + "focus" => ("focus", "Teams\nnach vorne"),
            P + "answer" => ("answer", "Abheben"),
            _ => ("blank", ""),
        };
    }

    static string DataUrl(string name)
    {
        if (ImageCache.TryGetValue(name, out var u)) return u;
        var f = Path.Combine(_dir, "imgs", name + ".png");
        u = "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(f));
        return ImageCache[name] = u;
    }

    /// <summary>Bild/Titel nur senden, wenn sich etwas geändert hat.</summary>
    static void Update(string ctx)
    {
        if (!Contexts.TryGetValue(ctx, out var c)) return;
        var (img, title) = Look(c.Action, c.Settings);
        if (img != c.Image) { c.Image = img; Send(new JsonObject { ["event"] = "setImage", ["context"] = ctx, ["payload"] = new JsonObject { ["image"] = DataUrl(img), ["target"] = 0 } }); }
        if (title != c.Title) { c.Title = title; Send(new JsonObject { ["event"] = "setTitle", ["context"] = ctx, ["payload"] = new JsonObject { ["title"] = title, ["target"] = 0 } }); }
    }

    // ------------------------------------------------------------------ Tastendruck

    static async Task Press(string action, JsonObject s)
    {
        if (!Visible(action, s)) return;                       // ausgeblendet → keine Funktion
        async Task TeamsOr(string cmd, string? fallback, JsonObject? prm = null)
        {
            if (!await _teams.Send(cmd, prm) && fallback != null) Combo(fallback);
        }
        try
        {
            switch (action)
            {
                case P + "mute": await TeamsOr("toggle-mute", "ctrl+shift+m"); break;
                case P + "camera": await TeamsOr("toggle-video", "ctrl+shift+o"); break;
                case P + "hand":
                    if (_teams.ChatActive && S(s, "emoji") is { } he) TypeText(he);
                    else await TeamsOr("toggle-hand", "ctrl+shift+k");
                    break;
                case P + "leave": await TeamsOr("leave-call", "ctrl+shift+h"); break;
                case P + "reaction":
                    if (_teams.ChatActive && S(s, "emoji") is { } e) TypeText(e);
                    else await TeamsOr("send-reaction", null, new JsonObject { ["type"] = S(s, "reaction") ?? "like" });
                    break;
                case P + "emoji":
                    if (_teams.ChatActive) TypeText(S(s, "emoji") ?? "🙂");
                    break;
                case P + "focus":
                    if (!Focus(["ms-teams", "Teams"], null)) Launch("msteams:");
                    break;
                case P + "answer":
                    // Teams kann Anrufe nur per Tastenkürzel annehmen – dafür muss es vorne sein
                    Focus(["ms-teams", "Teams"], null);
                    await Task.Delay(300);
                    Combo("ctrl+shift+s");
                    break;
            }
        }
        catch (Exception ex) { Log.Error($"{action}: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ Diagnose

    static int Probe(bool menu)
    {
        string text = "";
        var t = new Thread(() =>
        {
            try
            {
                if (!OperatingSystem.IsWindows()) { text = "Nur unter Windows."; return; }
                var uia = new TeamsUia();
                text = $"Teams Control probe {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" +
                       uia.Probe(["microphone-button", "video-button", "reaction-menu-button", "hangup-button"]);
                Console.WriteLine("Chat-Test: Klicke in den nächsten 8 Sekunden in Teams in ein Chat-Eingabefeld …");
                for (int i = 8; i > 0; i--) { Console.Write($"{i} "); Thread.Sleep(1000); }
                Console.WriteLine();
                text += new TeamsUia().ProbeFocus();
                if (menu)
                    text += new TeamsUia().ProbeMenu("reaction-menu-button",
                        ["raisehands-button", "like-button", "heart-button", "applause-button", "laugh-button", "surprised-button"]);
            }
            catch (Exception e) { text = "Fehler: " + e; }
        });
        if (OperatingSystem.IsWindows()) t.SetApartmentState(ApartmentState.MTA);
        t.Start(); t.Join();
        Console.WriteLine(text);
        var log = Path.Combine(_dir, "teams-probe.log");
        File.WriteAllText(log, text);
        Console.WriteLine($"Gespeichert: {log}");
        return 0;
    }
}

/// <summary>Simuliertes Teams für Tests: Zustand aus einer JSON-Datei, Aktionen werden protokolliert.</summary>
static class FakeTeams
{
    sealed class Backend(string file) : TeamsClient.IBackend
    {
        JsonObject Read() { try { return JsonNode.Parse(File.ReadAllText(file))!.AsObject(); } catch (Exception) { return new JsonObject(); } }
        public bool TeamsRunning() => Read()["running"]?.GetValue<bool>() == true;
        public string? ReadName(string id) => (string?)Read()["names"]?[id];
        public bool ChatFocused() => Read()["chat"]?.GetValue<bool>() == true;
        public bool Press(string id) { if (ReadName(id) == null) return false; Log(id); return true; }
        public bool PressMenuItem(string m, string i) { if (ReadName("microphone-button") == null) return false; Log(m + ">" + i); return true; }
        readonly object _l = new();
        public void Log(string s) { lock (_l) File.AppendAllText(file + ".log", s + "\n"); }
    }

    public static void Install(string file)
    {
        var b = new Backend(file);
        TeamsClient.CreateBackend = () => b;
        TeamsPlugin.Combo = c => b.Log("combo:" + c);
        TeamsPlugin.TypeText = t => b.Log("text:" + t);
        TeamsPlugin.Focus = (_, _) => { b.Log("focus"); return true; };
        TeamsPlugin.Launch = u => b.Log("launch:" + u);
    }
}
