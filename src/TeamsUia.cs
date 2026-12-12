using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace TeamsControl;

/// <summary>
/// Steuert das neue Teams über UI Automation (die Bedienungshilfen-Schnittstelle von Windows).
/// Nötig, weil Microsoft die lokale Teams-API (ws://localhost:8124) am 30.06.2026 abgeschaltet hat (MC1266901).
///
/// Vorgehen und Kennungen nach danswett/streamdeck-teams-control (MIT-Lizenz):
///  • Chromium baut seinen Bedienungshilfen-Baum erst nach WM_GETOBJECT an seine Fenster auf („anstupsen“).
///  • Knöpfe werden per AutomationId gefunden (sprachunabhängig, z. B. "microphone-button").
///  • Geklickt wird per PostMessage an das Chromium-Renderfenster – das holt Teams nicht in den Vordergrund.
///    Klappt das nicht, wird UI Automation „Invoke“ benutzt (das aktiviert das Teams-Fenster).
/// Muss auf einem MTA-Thread benutzt werden (TeamsClient sorgt dafür).
/// </summary>
public sealed class TeamsUia
{
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
    [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    const uint WM_GETOBJECT = 0x003D, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202;
    static readonly IntPtr OBJID_CLIENT = new(-4);

    IUIAutomation? _uia;
    IntPtr _meeting;                                   // Fenster mit der Meeting-Leiste
    long _lastScan;
    readonly Dictionary<IntPtr, long> _nudged = new();

    IUIAutomation Uia => _uia ??= (IUIAutomation)new CUIAutomation();

    public bool TeamsRunning() => Pids().Count > 0;

    static HashSet<uint> _pids = new();
    static long _pidsAt = -10_000;

    /// <summary>Prozess-IDs von Teams (2 s zwischengespeichert – die Abfrage aller Prozesse ist teuer).</summary>
    static HashSet<uint> Pids()
    {
        if (Environment.TickCount64 - _pidsAt < 2000) return _pids;
        var set = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName("ms-teams")) { set.Add((uint)p.Id); p.Dispose(); }
        _pidsAt = Environment.TickCount64;
        return _pids = set;
    }

    // Eingabefeld eines Chats (auch der Meeting-Chat): Beschriftung oder Fenstertitel „Chat | …“
    static readonly System.Text.RegularExpressions.Regex ChatBox = new(
        @"nachricht|antwort|message|reply|chat", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>true, wenn Teams vorne ist und der Cursor in einem Chat-Eingabefeld steht.</summary>
    public bool ChatFocused() => FocusInfo() is { } f && f.chat;

    (bool chat, int type, string name, string title)? FocusInfo()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return null;
        GetWindowThreadProcessId(fg, out var pid);
        if (!Pids().Contains(pid)) return null;
        Nudge(fg);
        try
        {
            var el = Uia.GetFocusedElement();
            if (el == null) return null;
            int type = el.CurrentControlType;
            string name = el.CurrentName ?? "";
            var sbt = new StringBuilder(512);
            GetWindowTextW(fg, sbt, sbt.Capacity);
            var title = sbt.ToString();
            bool editable = type == UiaIds.EditControl || type == UiaIds.DocumentControl;
            bool chat = editable && (ChatBox.IsMatch(name) || title.StartsWith("Chat", StringComparison.OrdinalIgnoreCase));
            return (chat, type, name, title);
        }
        catch (COMException) { return null; }
    }

    static List<IntPtr> TeamsWindows()
    {
        var pids = Pids();
        var list = new List<IntPtr>();
        if (pids.Count == 0) return list;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pids.Contains(pid) && IsWindowVisible(h)) list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Chromium-Bedienungshilfen für ein Fenster und alle Unterfenster einschalten.</summary>
    void Nudge(IntPtr top, bool force = false)
    {
        var now = Environment.TickCount64;
        var hs = new List<IntPtr> { top };
        EnumChildWindows(top, (h, _) => { hs.Add(h); return true; }, IntPtr.Zero);
        if (_nudged.Count > 500) _nudged.Clear();
        foreach (var h in hs)
        {
            if (!force && _nudged.TryGetValue(h, out var t) && now - t < 20_000) continue;
            _nudged[h] = now;
            SendMessageTimeoutW(h, WM_GETOBJECT, IntPtr.Zero, OBJID_CLIENT, 0x0002, 250, out _);
        }
    }

    IUIAutomationElement? FindIn(IntPtr hwnd, string automationId)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return null;
        try
        {
            var root = Uia.ElementFromHandle(hwnd);
            var cond = Uia.CreatePropertyCondition(UiaIds.AutomationIdProperty, automationId);
            return root.FindFirst(UiaIds.ScopeDescendants, cond);
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
    }

    /// <summary>Meeting-Fenster suchen (das mit dem Mikro-Knopf). Höchstens alle 3 s eine volle Suche.</summary>
    IntPtr MeetingWindow(bool forceScan = false)
    {
        if (_meeting != IntPtr.Zero && IsWindow(_meeting)) return _meeting;
        var now = Environment.TickCount64;
        if (!forceScan && now - _lastScan < 3000) return IntPtr.Zero;
        _lastScan = now;
        foreach (var w in TeamsWindows())
        {
            Nudge(w);
            if (FindIn(w, "microphone-button") != null) return _meeting = w;
        }
        return IntPtr.Zero;
    }

    IUIAutomationElement? Find(string automationId)
    {
        var m = MeetingWindow();
        var el = FindIn(m, automationId);
        if (el != null) return el;
        if (automationId == "microphone-button" && m != IntPtr.Zero)
        {
            _meeting = IntPtr.Zero;             // Meeting-Fenster weg oder Leiste verdeckt → neu suchen
            m = MeetingWindow(forceScan: true);
            return FindIn(m, automationId);
        }
        // Menüeinträge können in einem eigenen Popup-Fenster liegen
        foreach (var w in TeamsWindows())
            if (w != m && (el = FindIn(w, automationId)) != null) return el;
        return null;
    }

    public string? ReadName(string automationId)
    {
        try { return Find(automationId)?.CurrentName; }
        catch (COMException) { return null; }
    }

    static IntPtr RenderWidget(IntPtr top)
    {
        var found = IntPtr.Zero;
        var sb = new StringBuilder(256);
        EnumChildWindows(top, (h, _) =>
        {
            sb.Clear();
            GetClassNameW(h, sb, sb.Capacity);
            if (sb.ToString() != "Chrome_RenderWidgetHostHWND") return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    /// <summary>Klickt per Nachricht in das Renderfenster (kein Fokuswechsel), sonst per UIA-Invoke.</summary>
    bool Click(IUIAutomationElement el)
    {
        try
        {
            var r = el.CurrentBoundingRectangle;
            var widget = RenderWidget(_meeting);
            if (widget != IntPtr.Zero && r.Right > r.Left && r.Bottom > r.Top)
            {
                var p = new POINT { X = (r.Left + r.Right) / 2, Y = (r.Top + r.Bottom) / 2 };
                if (ScreenToClient(widget, ref p))
                {
                    var lp = (IntPtr)((p.Y << 16) | (p.X & 0xFFFF));
                    PostMessageW(widget, WM_MOUSEMOVE, IntPtr.Zero, lp);
                    PostMessageW(widget, WM_LBUTTONDOWN, (IntPtr)1, lp);
                    if (PostMessageW(widget, WM_LBUTTONUP, IntPtr.Zero, lp)) return true;
                }
            }
        }
        catch (COMException) { }
        Log.Debug("Teams: Klick per Nachricht nicht möglich, nutze UI-Automation-Invoke");
        return Invoke(el);
    }

    static bool Invoke(IUIAutomationElement el)
    {
        try
        {
            var iid = typeof(IUIAutomationInvokePattern).GUID;
            var p = el.GetCurrentPatternAs(UiaIds.InvokePattern, ref iid);
            if (p != IntPtr.Zero)
            {
                var inv = (IUIAutomationInvokePattern)Marshal.GetObjectForIUnknown(p);
                Marshal.Release(p);
                inv.Invoke();
                return true;
            }
        }
        catch (COMException) { }
        return false;
    }

    static void Collapse(IUIAutomationElement el)
    {
        try
        {
            var iid = typeof(IUIAutomationExpandCollapsePattern).GUID;
            var p = el.GetCurrentPatternAs(UiaIds.ExpandCollapsePattern, ref iid);
            if (p == IntPtr.Zero) return;
            var ec = (IUIAutomationExpandCollapsePattern)Marshal.GetObjectForIUnknown(p);
            Marshal.Release(p);
            ec.Collapse();
        }
        catch (COMException) { }
    }

    public bool Press(string automationId)
    {
        var el = Find(automationId);
        return el != null && Click(el);
    }

    /// <summary>Menü öffnen (z. B. Reaktionen), Eintrag klicken, Menü wieder schließen.</summary>
    public bool PressMenuItem(string menuId, string itemId)
    {
        var host = Find(menuId);
        if (host == null || !Click(host)) return false;
        IUIAutomationElement? item = null;
        for (int i = 0; i < 15 && item == null; i++) { Thread.Sleep(100); item = Find(itemId); }
        if (item == null) { Log.Warn($"Teams: Menüeintrag '{itemId}' nicht gefunden"); Close(menuId, host); return false; }
        var ok = Click(item);
        // Ein Klick auf den Eintrag schließt das Menü meist selbst; bleibt es offen, verdeckt es die Leiste.
        Thread.Sleep(400);
        if (Find(itemId) != null) Close(menuId, host);
        return ok;
    }

    void Close(string menuId, IUIAutomationElement host)
    {
        Collapse(host);
        Thread.Sleep(200);
        if (Find(menuId) is { } h && Find("microphone-button") == null) Click(h);
    }

    // ------------------------------------------------------------------ Knöpfe nach Beschriftung

    /// <summary>Anklickbare Elemente (Knöpfe, Menüeinträge …) eines Fensters.</summary>
    IEnumerable<IUIAutomationElement> Clickables(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) yield break;
        IUIAutomationElementArray? all;
        try { all = Uia.ElementFromHandle(hwnd).FindAll(UiaIds.ScopeDescendants, Uia.CreateTrueCondition()); }
        catch (COMException) { yield break; }
        catch (InvalidCastException) { yield break; }
        if (all == null) yield break;
        int n;
        try { n = all.Length; } catch (COMException) { yield break; }
        for (int i = 0; i < n; i++)
        {
            IUIAutomationElement el; int type;
            try { el = all.GetElement(i); type = el.CurrentControlType; } catch (COMException) { continue; }
            if (type is UiaIds.ButtonControl or UiaIds.MenuItemControl or UiaIds.SplitButtonControl or UiaIds.ListItemControl or UiaIds.TabItemControl)
                yield return el;
        }
    }

    /// <summary>
    /// Knopf suchen: erst per AutomationId, dann per Beschriftung (deutsch/englisch).
    /// Gesucht wird im Meeting-Fenster zuerst, dann in allen anderen Teams-Fenstern.
    /// </summary>
    IUIAutomationElement? FindButton(string[] ids, System.Text.RegularExpressions.Regex names, out IntPtr window)
    {
        window = IntPtr.Zero;
        var m = MeetingWindow(forceScan: true);
        var wins = TeamsWindows();
        var order = m != IntPtr.Zero ? new[] { m }.Concat(wins.Where(w => w != m)).ToList() : wins;
        foreach (var w in order)
        {
            Nudge(w);
            foreach (var id in ids)
                if (FindIn(w, id) is { } byId) { window = w; return byId; }
        }
        foreach (var w in order)
            foreach (var el in Clickables(w))
            {
                string name;
                try { name = el.CurrentName ?? ""; } catch (COMException) { continue; }
                if (name.Length > 0 && names.IsMatch(name)) { window = w; return el; }
            }
        return null;
    }

    /// <summary>Knopf per AutomationId oder Beschriftung klicken.</summary>
    public bool PressButton(string[] ids, System.Text.RegularExpressions.Regex names)
    {
        var el = FindButton(ids, names, out var w);
        if (el == null) return false;
        var keep = _meeting;
        if (w != IntPtr.Zero) _meeting = w;         // Click() klickt in das Renderfenster dieses Fensters
        try { return Click(el); }
        finally { _meeting = keep; }
    }

    /// <summary>Sichtbare Teams-Fenster (für „Ausklappen“: neues Fenster erkennen).</summary>
    public HashSet<IntPtr> WindowSet() => TeamsWindows().ToHashSet();

    /// <summary>Fenster nach vorne holen und maximieren; danach „Vollbild“ in Teams versuchen.</summary>
    public void Fullscreen(IntPtr w, System.Text.RegularExpressions.Regex fullNames)
    {
        ShowWindow(w, 3);                 // SW_MAXIMIZE
        SetForegroundWindow(w);
        Thread.Sleep(600);
        Nudge(w, force: true);
        Thread.Sleep(300);
        foreach (var el in Clickables(w))
        {
            string name;
            try { name = el.CurrentName ?? ""; } catch (COMException) { continue; }
            if (!fullNames.IsMatch(name)) continue;
            var keep = _meeting; _meeting = w;
            try { Click(el); } finally { _meeting = keep; }
            return;
        }
    }

    /// <summary>Für die Diagnose: alle Knöpfe mit Beschriftung und AutomationId auflisten.</summary>
    public string ProbeButtons()
    {
        var sb = new StringBuilder();
        var sbt = new StringBuilder(512);
        foreach (var w in TeamsWindows())
        {
            Nudge(w, force: true);
            Thread.Sleep(500);
            sbt.Clear(); GetWindowTextW(w, sbt, sbt.Capacity);
            sb.AppendLine($"Knöpfe in Fenster 0x{w.ToInt64():X} \"{sbt}\":");
            foreach (var el in Clickables(w))
            {
                try
                {
                    var name = el.CurrentName ?? "";
                    var id = el.CurrentAutomationId ?? "";
                    if (name.Length == 0 && id.Length == 0) continue;
                    sb.AppendLine($"  [{el.CurrentControlType}] \"{name}\"  id={id}");
                }
                catch (COMException) { }
            }
        }
        return sb.ToString();
    }

    /// <summary>Für die Diagnose: was sieht das Plugin in Teams?</summary>
    public string Probe(IEnumerable<string> ids)
    {
        var sb = new StringBuilder();
        var pids = Pids();
        sb.AppendLine($"Teams-Prozesse (ms-teams): {pids.Count}");
        var sbt = new StringBuilder(512);
        foreach (var w in TeamsWindows())
        {
            Nudge(w, force: true);
            sbt.Clear(); GetWindowTextW(w, sbt, sbt.Capacity);
            sb.AppendLine($"Fenster 0x{w.ToInt64():X}: \"{sbt}\"  Renderfenster: {(RenderWidget(w) != IntPtr.Zero ? "ja" : "nein")}");
        }
        Thread.Sleep(1500); // Chromium braucht nach dem Anstupsen etwas
        _meeting = IntPtr.Zero;
        var m = MeetingWindow(forceScan: true);
        sb.AppendLine(m == IntPtr.Zero ? "Meeting-Fenster: NICHT gefunden" : $"Meeting-Fenster: 0x{m.ToInt64():X}");
        foreach (var id in ids)
        {
            var el = Find(id);
            string name = "", rect = "";
            try { if (el != null) { name = el.CurrentName; var r = el.CurrentBoundingRectangle; rect = $"{r.Left},{r.Top}-{r.Right},{r.Bottom}"; } }
            catch (COMException e) { name = "Fehler " + e.Message; }
            sb.AppendLine($"  {id,-22} {(el == null ? "fehlt" : $"gefunden  \"{name}\"  [{rect}]")}");
        }
        return sb.ToString();
    }

    /// <summary>Für die Diagnose: worauf liegt der Tastaturfokus, wird es als Chat erkannt?</summary>
    public string ProbeFocus()
    {
        var f = FocusInfo();
        return f == null
            ? "Fokus: Teams ist nicht im Vordergrund (oder Fokus nicht lesbar)\n"
            : $"Fokus: Typ {f.Value.type}, Name \"{f.Value.name}\", Fenster \"{f.Value.title}\" → Chat erkannt: {(f.Value.chat ? "JA" : "nein")}\n";
    }

    /// <summary>Für die Diagnose: Menü öffnen, Einträge prüfen, wieder schließen.</summary>
    public string ProbeMenu(string menuId, IEnumerable<string> itemIds)
    {
        var sb = new StringBuilder();
        var host = Find(menuId);
        if (host == null) return $"Menü {menuId}: nicht gefunden\n";
        sb.AppendLine($"Menü {menuId} öffnen: {(Click(host) ? "ok" : "fehlgeschlagen")}");
        Thread.Sleep(1200);
        foreach (var id in itemIds)
        {
            var el = Find(id);
            string name = "";
            try { name = el?.CurrentName ?? ""; } catch (COMException) { }
            sb.AppendLine($"  {id,-22} {(el == null ? "fehlt" : $"gefunden  \"{name}\"")}");
        }
        Close(menuId, host);
        Thread.Sleep(300);
        sb.AppendLine($"Menü wieder zu: {(Find("microphone-button") != null ? "ja" : "NEIN – bitte in Teams schließen")}");
        return sb.ToString();
    }
}
