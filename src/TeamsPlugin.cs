using System.Diagnostics;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

// Das Plugin steuert Teams über Windows-APIs und läuft nur unter Windows.
[assembly: System.Runtime.Versioning.SupportedOSPlatform("windows")]

namespace TeamsControl;

/// <summary>
/// Teams-Plugin im Stream-Deck/OpenDeck-Format (läuft unter BullDeck, aber grundsätzlich auch unter Stream Deck/OpenDeck).
/// Start: TeamsControl.exe -port P -pluginUUID U -registerEvent registerPlugin -info {...}
///        TeamsControl.exe probe [--menu] [--buttons]   → prüft, ob die Teams-Knöpfe gefunden werden (teams-probe.log);
///        --buttons listet alle Knöpfe mit Beschriftung und AutomationId (für Freigabe, Ausklappen, Steuerung, Kommentar)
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


    const string P = "com.github.bullworks-at.teamscontrol.";
    static readonly Dictionary<string, string> EmojiImages = new()
    {
        ["👍"] = "like", ["❤️"] = "love", ["❤"] = "love", ["😂"] = "joy", ["😊"] = "smile", ["😮"] = "wow",
        ["😢"] = "cry", ["🙏"] = "pray", ["🎉"] = "party", ["😆"] = "laugh", ["👏"] = "applause",
        // Teams-Kürzel: werden als Text getippt, Teams macht daraus sein eigenes (animiertes) Emoji
        ["(dream)"] = "1f4ad", ["(headbang)"] = "1f918", ["(call)"] = "1f4de", ["(highfive)"] = "270b",
        ["(rock)"] = "1f918", ["(ttm)"] = "1f5e3", ["(whew)"] = "1f605", ["(facepalm)"] = "1f926",
        ["(yn)"] = "1f91e", ["(beermugs)"] = "1f37b", ["(beer)"] = "1f37a", ["(cheers)"] = "1f942",
        ["(fistbump)"] = "1f44a", ["(cake)"] = "1f382", ["(champagne)"] = "1f37e", ["(questionmark)"] = "2753",
        ["(dollar)"] = "1f4b2",
    };
    static readonly Dictionary<string, string?> EmojiImageCache = new();
    static readonly HashSet<string> Reactions = ["like", "love", "applause", "laugh", "wow"];

    public static int Main(string[] args)
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); } catch (EntryPointNotFoundException) { }
        if (args.Length > 0 && args[0] == "probe") return Probe(args.Contains("--menu"), args.Contains("--buttons"));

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

    /// <summary>Teams-Zustand, nach dem sich Aussehen und Funktion der Tasten richten.</summary>
    internal readonly record struct TeamsView(bool InMeeting, bool ChatActive, bool? IsMuted, bool? IsVideoOn);

    static TeamsView View() => new(_teams.InMeeting, _teams.ChatActive, _teams.IsMuted, _teams.IsVideoOn);

    /// <summary>Soll die Taste gerade sichtbar sein?</summary>
    internal static bool Visible(string action, JsonObject s, TeamsView t)
    {
        if (action is P + "focus" or P + "answer") return true;
        if (S(s, "visibility") == "always") return true;
        bool meeting = t.InMeeting, chat = t.ChatActive;
        return action switch
        {
            P + "share" or P + "popout" or P + "control" or P + "annotate" => meeting,
            P + "emoji" => chat,
            P + "reaction" or P + "hand" => meeting || (chat && S(s, "emoji") != null) || (action == P + "hand" && chat),
            _ => meeting || chat,
        };
    }

    /// <summary>Bild (Datei in imgs) und Titel je nach Teams-Zustand.</summary>
    internal static (string image, string? title) Look(string action, JsonObject s, TeamsView t)
    {
        if (!Visible(action, s, t)) return ("blank", "");
        bool chat = t.ChatActive;
        // Mit Bild: nur das Bild; ohne Bild: das Emoji als Text auf neutralem Hintergrund
        (string, string?) EmojiLook(string e) => EmojiImage(e) is { } img ? (img, "") : ("focus", e);
        return action switch
        {
            P + "mute" => (t.IsMuted switch { true => "mute_off", false when t.InMeeting => "mute_on", _ => "mute_idle" }, ""),
            P + "camera" => (t.IsVideoOn switch { true => "camera_on", false when t.InMeeting => "camera_off", _ => "camera_idle" }, ""),
            P + "reaction" or P + "hand" when chat && S(s, "emoji") is { } e => EmojiLook(e),
            P + "hand" => ("hand", "Hand"),
            P + "reaction" => ("reaction_" + (Reactions.Contains(S(s, "reaction") ?? "") ? S(s, "reaction") : "like"), ""),
            P + "emoji" => EmojiLook(S(s, "emoji") ?? "🙂"),
            P + "leave" => ("leave", "Auflegen"),
            P + "focus" => ("focus", "Teams\nnach vorne"),
            // Abheben/Auflegen in einer Taste: im Gespräch rot zum Auflegen, sonst grün zum Abheben
            P + "answer" => t.InMeeting ? ("leave", "Auflegen") : ("answer", "Abheben"),
            P + "share" => ("share", "Freigeben"),
            P + "popout" => ("popout", "Ausklappen"),
            P + "control" => ("control", "Steuerung"),
            P + "annotate" => ("annotate", "Kommentar"),
            _ => ("blank", ""),
        };
    }

    /// <summary>
    /// Bild zu einem Emoji: die benannten Bilder oben oder imgs/emoji_&lt;Codepoints&gt;.png
    /// (z. B. 😀 → emoji_1f600, 😶‍🌫️ → emoji_1f636-200d-1f32b). null, wenn es kein Bild gibt.
    /// </summary>
    static string? EmojiImage(string e)
    {
        if (EmojiImages.TryGetValue(e, out var known)) return "emoji_" + known;
        if (EmojiImageCache.TryGetValue(e, out var cached)) return cached;
        var name = EmojiFileName(e);
        string? result = File.Exists(Path.Combine(_dir, "imgs", name + ".png")) ? name : null;
        return EmojiImageCache[e] = result;
    }

    /// <summary>Dateiname (ohne .png) für ein Emoji: Codepoints in Hex, ohne Variantenwähler FE0F.</summary>
    internal static string EmojiFileName(string e) =>
        "emoji_" + string.Join("-", e.EnumerateRunes().Where(r => r.Value != 0xFE0F).Select(r => r.Value.ToString("x")));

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
        var (img, title) = Look(c.Action, c.Settings, View());
        if (img != c.Image) { c.Image = img; Send(new JsonObject { ["event"] = "setImage", ["context"] = ctx, ["payload"] = new JsonObject { ["image"] = DataUrl(img), ["target"] = 0 } }); }
        if (title != c.Title) { c.Title = title; Send(new JsonObject { ["event"] = "setTitle", ["context"] = ctx, ["payload"] = new JsonObject { ["title"] = title, ["target"] = 0 } }); }
    }

    // ------------------------------------------------------------------ Tastendruck

    static async Task Press(string action, JsonObject s)
    {
        if (!Visible(action, s, View())) return;                      // ausgeblendet → keine Funktion
        async Task TeamsOr(string cmd, string? fallback, JsonObject? prm = null)
        {
            if (!await _teams.Send(cmd, prm) && fallback != null) Input.Combo(fallback);
        }
        try
        {
            switch (action)
            {
                case P + "mute": await TeamsOr("toggle-mute", "ctrl+shift+m"); break;
                case P + "camera": await TeamsOr("toggle-video", "ctrl+shift+o"); break;
                case P + "hand":
                    if (_teams.ChatActive && S(s, "emoji") is { } he) Input.Type(he);
                    else await TeamsOr("toggle-hand", "ctrl+shift+k");
                    break;
                case P + "leave": await TeamsOr("leave-call", "ctrl+shift+h"); break;
                case P + "reaction":
                    if (_teams.ChatActive && S(s, "emoji") is { } e) Input.Type(e);
                    else await TeamsOr("send-reaction", null, new JsonObject { ["type"] = S(s, "reaction") ?? "like" });
                    break;
                case P + "emoji":
                    if (_teams.ChatActive) Input.Type(S(s, "emoji") ?? "🙂");
                    break;
                case P + "share": await TeamsOr("share", "ctrl+shift+e"); break;
                case P + "popout":
                    await TeamsOr("popout", null, new JsonObject { ["fullscreen"] = S(s, "fullscreen") != "no" });
                    break;
                case P + "control": await TeamsOr("take-control", null); break;
                case P + "annotate": await TeamsOr("annotate", null); break;
                case P + "focus":
                    if (!WindowFocus.Activate(["ms-teams", "Teams"], null)) Process.Start(new ProcessStartInfo("msteams:") { UseShellExecute = true });
                    break;
                case P + "answer" when _teams.InMeeting:
                    await TeamsOr("leave-call", "ctrl+shift+h");
                    break;
                case P + "answer":
                    // Teams kann Anrufe nur per Tastenkürzel annehmen – dafür muss es vorne sein
                    WindowFocus.Activate(["ms-teams", "Teams"], null);
                    await Task.Delay(300);
                    Input.Combo("ctrl+shift+s");
                    break;
            }
        }
        catch (Exception ex) { Log.Error($"{action}: {ex.Message}"); }
    }

    // ------------------------------------------------------------------ Diagnose

    static int Probe(bool menu, bool buttons = false)
    {
        string text = "";
        var t = new Thread(() =>
        {
            try
            {
                var uia = new TeamsUia();
                text = $"Teams Control probe {DateTime.Now:yyyy-MM-dd HH:mm:ss}\n" +
                       uia.Probe(["microphone-button", "video-button", "reaction-menu-button", "hangup-button"]);
                Console.WriteLine("Chat-Test: Klicke in den nächsten 8 Sekunden in Teams in ein Chat-Eingabefeld …");
                for (int i = 8; i > 0; i--) { Console.Write($"{i} "); Thread.Sleep(1000); }
                Console.WriteLine();
                text += new TeamsUia().ProbeFocus();
                if (buttons) text += new TeamsUia().ProbeButtons();
                if (menu)
                    text += new TeamsUia().ProbeMenu("reaction-menu-button",
                        ["raisehands-button", "like-button", "heart-button", "applause-button", "laugh-button", "surprised-button"]);
            }
            catch (Exception e) { text = "Fehler: " + e; }
        });
        t.SetApartmentState(ApartmentState.MTA);
        t.Start(); t.Join();
        Console.WriteLine(text);
        var log = Path.Combine(_dir, "teams-probe.log");
        File.WriteAllText(log, text);
        Console.WriteLine($"Gespeichert: {log}");
        return 0;
    }
}
