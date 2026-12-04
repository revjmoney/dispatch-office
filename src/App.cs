using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

public class App {
    public const string Id = "DispatchOffice", Name = "Dispatch Office", Repo = "https://github.com/revjmoney/office-of-useless-software";
    public const double HeldAfterSeconds = 120;
    public readonly IShell Shell; public readonly Func<DateTime> Now;
    public Settings Set; public Manifest Man; public Desk Desk;
    public readonly Dictionary<Slip, SlipWindow> Windows = new Dictionary<Slip, SlipWindow>();
    public readonly List<Package> HeldBack = new List<Package>();
    public ManifestWindow ManifestWin;
    public bool Ended, Holder, QuietNow;
    DateTime? quietEnded; DateTime nextQuietCheck, lastRetry;
    public Func<DateTime> Wall = delegate { return DateTime.Now; };   // the Manifest shows the wall clock; the schedule runs on Now
    readonly List<Slip> toSign = new List<Slip>();
    readonly List<KeyValuePair<DateTime, Action>> demo = new List<KeyValuePair<DateTime, Action>>();
    Host host; ContextMenuStrip menu; bool ending; ToolStripMenuItem muteItem, routesMenu, pendingMenu;

    public App(IShell s, Func<DateTime> now) { Shell = s; Now = now; }
    public ContextMenuStrip Menu { get { return menu; } }
    public IntPtr HostHandle { get { return host.Handle; } }

    // Ctrl+Alt+Q is shared by every Office program: the first one holds it, later ones listen for the leave message.
    public bool Start() {
        host = new Host(this); IntPtr h = host.Handle;
        if (Shell.RegisterQuit(h)) { Holder = true; Shell.HoldOffice(); }
        else if (!Shell.OfficeHolds()) { host.Dispose(); Ended = true; return false; }
        Set = Settings.Load(Shell.SettingsDir); Man = Manifest.Load(Shell.SettingsDir);
        lastRetry = Now();
        Desk = new Desk(Shell.Files, Shell.Procs, Now, NextNumber);
        Desk.SetRoutes(Set.Routes);
        BuildMenu();
        return true;
    }
    int NextNumber() { Set.Slips++; Set.Save(); return Set.Slips; }

    public void Tick() {
        if (Ended) return;
        DateTime now = Now();
        if (!Holder && (now - lastRetry).TotalSeconds >= 5) { lastRetry = now; if (Shell.RegisterQuit(host.Handle)) { Holder = true; Shell.HoldOffice(); } }
        if (now >= nextQuietCheck) {
            nextQuietCheck = now.AddSeconds(1);
            bool q = false; try { q = Shell.Quiet(); } catch (Exception) { }
            if (QuietNow && !q) quietEnded = now;
            if (q) quietEnded = null;
            QuietNow = q;
        }
        foreach (Slip s in toSign.ToArray()) { toSign.Remove(s); SignNow(s); }

        // Quiet Hours: no new window and no bell. What arrives is logged and held, and comes as one slip after quiet ends.
        Desk.Holding = QuietNow;
        TickResult r = Desk.Tick();
        bool changed = r.Ended.Count > 0;
        if (r.Held.Count > 0) { foreach (Package p in r.Held) Log(p); HeldBack.AddRange(r.Held); changed = true; }
        foreach (Slip s in r.NewSlips) { Log(s); Show(s); }
        foreach (Slip s in r.Grown) { Log(s); SlipWindow w; if (Windows.TryGetValue(s, out w)) { w.Fill(); Arrange(); } }
        if (r.Ring && !QuietNow && Windows.Count > 0) Bell();
        if (!QuietNow && HeldBack.Count > 0 && quietEnded != null && (now - quietEnded.Value).TotalSeconds >= HeldAfterSeconds) {
            Slip h = Desk.Held(new List<Package>(HeldBack)); HeldBack.Clear(); quietEnded = null;
            Show(h); Bell(); changed = true;
        }
        for (int i = demo.Count - 1; i >= 0; i--) if (now >= demo[i].Key) { Action a = demo[i].Value; demo.RemoveAt(i); a(); }
        if (changed) UpdateTip();
    }

    void Log(Slip s) { if (s.Sample) return; foreach (Package p in s.Items) Log(p); }
    void Log(Package p) {
        if (p.Logged) return;
        p.Logged = true; Man.Add(Wall(), Words.Logged(p));
        if (ManifestWin != null && !ManifestWin.IsDisposed) ManifestWin.Fill(Man);
    }
    void Bell() { if (!Set.Mute) Shell.Play(Sounds.Bell()); }

    void Show(Slip s) {
        if (Ended) return;
        Monitor m = Layout.Primary(Shell.Monitors());
        SlipWindow w = new SlipWindow(s, m.Scale);
        w.OpenClicked = delegate { Package p = w.Latest; if (p != null) Shell.Open(p.Path); };
        w.RevealClicked = delegate { Package p = w.Latest; if (p != null) Shell.Reveal(p.Path); };
        // Never dispose a window from inside its own button: the sign is handled on the next tick.
        w.Signed = delegate { if (!toSign.Contains(s)) toSign.Add(s); };
        Windows[s] = w;
        Arrange();
        w.Show();
        UpdateTip();
    }
    public void Sign(Slip s) { if (!toSign.Contains(s)) toSign.Add(s); }
    void SignNow(Slip s) {
        Desk.Sign(s);
        SlipWindow w; if (Windows.TryGetValue(s, out w)) { Windows.Remove(s); Kill(w); }
        if (Desk.Open.Count == 0) Shell.StopSound();
        Arrange(); UpdateTip();
    }
    // Slips stack down from the top right, oldest on top.
    public void Arrange() {
        if (Windows.Count == 0) return;
        Monitor m = Layout.Primary(Shell.Monitors()); int y = 0, gap = (int)(10 * m.Scale);
        foreach (Slip s in Desk.Open) {
            SlipWindow w; if (!Windows.TryGetValue(s, out w)) continue;
            Rectangle r = Layout.SlipAt(m, w.Size, y); r.Offset(Shell.Offset); w.Bounds = r; y += r.Height + gap;
        }
    }

    public void UpdateTip() {
        int routes = 0, pending = 0;
        foreach (Watcher w in Desk.Watchers) if (w.OneOff) pending++; else routes++;
        string t = Name + ": " + routes + (routes == 1 ? " route, " : " routes, ") + pending + (pending == 1 ? " dispatch pending" : " dispatches pending");
        if (HeldBack.Count > 0) t += ", " + HeldBack.Count + " held";
        Shell.TrayTip(t);
    }

    // ---- What the person asks for from the tray (prompted: these run even during quiet hours) ----

    public void AddRoute() {
        Route r = Shell.EditRoute(null, true); if (r == null || Ended) return;
        Set.Routes.Add(r); RoutesChanged();
    }
    public void EditRoute(Route old) {
        Route r = Shell.EditRoute(old, true); if (r == null || Ended) return;
        r.On = old.On; int i = Set.Routes.IndexOf(old); if (i < 0) return;
        Set.Routes[i] = r; RoutesChanged();
    }
    public void RemoveRoute(Route r) {
        if (!Shell.Ask("Close the route \"" + r.Name + "\"? Files arriving in " + r.Folder + " will no longer be delivered. The folder itself is not touched.", Name) || Ended) return;
        Set.Routes.Remove(r); RoutesChanged();
    }
    public void ToggleRoute(Route r) { r.On = !r.On; RoutesChanged(); }
    void RoutesChanged() { Set.Save(); Desk.SetRoutes(Set.Routes); UpdateTip(); }

    public Watcher DispatchFolder() {
        Route r = Shell.EditRoute(null, false); if (r == null || Ended) return null;
        Watcher w = Desk.Dispatch(r.Folder, r.Subdirs, r.Types); UpdateTip(); return w;
    }
    public Watcher DispatchProgram(ProcGoal goal) {
        ProcInfo p = Shell.PickProgram(goal); if (p == null || Ended) return null;
        Watcher w = Desk.Dispatch(p, goal); UpdateTip(); return w;
    }
    public void CancelDispatch(Watcher w) {
        if (!Shell.Ask("Cancel the dispatch \"" + w.Label + "\"?", Name) || Ended) return;
        Desk.Cancel(w); UpdateTip();
    }

    public static List<Package> SampleItems(int n) {
        string[] names = { "ComfyUI_00042_.png", "ComfyUI_00043_.png", "ComfyUI_00044_.png", "ComfyUI_00045_.png", "launch_film_final.mp4", "song_take_3.wav" };
        List<Package> l = new List<Package>();
        for (int i = 0; i < n; i++) {
            Package p = new Package(); p.Path = @"C:\Users\You\ComfyUI\output\" + names[i % names.Length]; p.Size = 1300000 + i * 41000;
            p.Took = TimeSpan.FromSeconds(16 + i * 5); p.For.Add("ComfyUI output"); l.Add(p);
        }
        return l;
    }
    public void Sample() { Sample(SampleItems(1), false); }
    void Sample(List<Package> items, bool held) {
        if (Ended) return;
        Slip s = Desk.Sample(items); s.Held = held; Show(s); Bell();
    }
    // The whole repertoire: one file, a batch, a program gone quiet, and what quiet hours hold back.
    public void RunDemo() {
        if (Ended) return;
        DateTime n = Now();
        demo.Add(new KeyValuePair<DateTime, Action>(n, delegate { Sample(SampleItems(1), false); }));
        demo.Add(new KeyValuePair<DateTime, Action>(n.AddSeconds(4), delegate { Sample(SampleItems(4), false); }));
        demo.Add(new KeyValuePair<DateTime, Action>(n.AddSeconds(8), delegate {
            Package p = new Package(); p.Program = "python.exe (PID 4120)"; p.Outcome = "quiet"; p.Took = TimeSpan.FromMinutes(72); p.For.Add("When python.exe (PID 4120) goes quiet");
            Sample(new List<Package> { p }, false);
        }));
        demo.Add(new KeyValuePair<DateTime, Action>(n.AddSeconds(12), delegate { Sample(SampleItems(2), true); }));
    }

    public void ShowManifest() {
        if (Ended) return;
        if (ManifestWin != null && !ManifestWin.IsDisposed) { ManifestWin.Fill(Man); if (Shell.MayActivate) ManifestWin.Activate(); return; }
        Monitor m = Layout.Primary(Shell.Monitors());
        ManifestWindow w = new ManifestWindow(m.Scale); w.Fill(Man);
        Rectangle r = Layout.CenterIn(m, w.Size); r.Offset(Shell.Offset); w.Bounds = r;
        w.FormClosed += delegate { if (ManifestWin == w) ManifestWin = null; };
        ManifestWin = w; w.Show();
    }
    public void Forget() {
        if (!Shell.Ask("Forget everything? This deletes your routes, the Manifest and the Office's settings. Your files are not touched.", Name) || Ended) return;
        Man.Clear(); Forget(Shell.SettingsDir);
        Set = Settings.Load(Shell.SettingsDir); Desk.SetRoutes(Set.Routes);
        if (muteItem != null) muteItem.Checked = Set.Mute;
        if (ManifestWin != null && !ManifestWin.IsDisposed) ManifestWin.Fill(Man);
        UpdateTip();
    }
    public static void Forget(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { } }
    void About() {
        if (Shell.Ask("The Dispatch Office, No. 9 of The Office of Useless Software.\r\n\r\n" +
            "INTERNAL AFFAIRS, CASE 9-D: this department has been reported as useful. Under Policy 5, reports of utility will be investigated. " +
            "The investigation is ongoing. In the meantime the Office regrets to confirm that it tells you when your renders and other long jobs are done.\r\n\r\n" +
            "It only watches. It never changes, moves or deletes a file, and never touches another program. Nothing goes over the network.\r\n\r\n" +
            "Free software under the GPL-3.0. By Rev. J. Money, jmscnc.com.\r\n\r\nOpen the Office's catalog in your browser?", "About the Dispatch Office"))
            Shell.Open(Repo);
    }

    void BuildMenu() {
        menu = new ContextMenuStrip();
        ToolStripMenuItem nd = new ToolStripMenuItem("New dispatch");
        nd.DropDownItems.Add(Item("Next file in a folder...", delegate { DispatchFolder(); }));
        nd.DropDownItems.Add(Item("When a program closes...", delegate { DispatchProgram(ProcGoal.Closed); }));
        nd.DropDownItems.Add(Item("When a program goes quiet...", delegate { DispatchProgram(ProcGoal.Quiet); }));
        menu.Items.Add(nd);
        pendingMenu = new ToolStripMenuItem("Pending dispatches"); pendingMenu.DropDownItems.Add("(none)");
        pendingMenu.DropDownOpening += delegate { FillPending(); };
        menu.Items.Add(pendingMenu);
        routesMenu = new ToolStripMenuItem("Routes"); routesMenu.DropDownItems.Add("(none)");
        routesMenu.DropDownOpening += delegate { FillRoutes(); };
        menu.Items.Add(routesMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("The Manifest...", ShowManifest));
        menu.Items.Add(Item("Ring the bell (sample slip)", Sample));
        muteItem = new ToolStripMenuItem("Mute the bell"); muteItem.Checked = Set.Mute;
        muteItem.Click += delegate { if (Ended) return; Set.Mute = !Set.Mute; Set.Save(); muteItem.Checked = Set.Mute; if (Set.Mute) Shell.StopSound(); };
        menu.Items.Add(muteItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Item("About the Dispatch Office...", About));
        menu.Items.Add(Item("Forget my settings...", Forget));
        menu.Items.Add(Item("Leave (Ctrl+Alt+Q)", Quit));
        menu.Opening += delegate { FillPending(); FillRoutes(); };
        Shell.ShowTray(menu, Pictures.TrayIcon(), Name);
        UpdateTip();
    }
    public void FillPending() {
        pendingMenu.DropDownItems.Clear();
        foreach (Watcher w in Desk.Watchers) if (w.OneOff) { Watcher x = w; pendingMenu.DropDownItems.Add(Item(Words.Short(x.Describe(), 70) + "  (cancel...)", delegate { CancelDispatch(x); })); }
        if (pendingMenu.DropDownItems.Count == 0) { ToolStripMenuItem none = new ToolStripMenuItem("(none)"); none.Enabled = false; pendingMenu.DropDownItems.Add(none); }
    }
    public void FillRoutes() {
        routesMenu.DropDownItems.Clear();
        foreach (Route r in Set.Routes) {
            Route x = r; string state = "";
            foreach (Watcher w in Desk.Watchers) if (!w.OneOff && w.Route == x && w.Folder.Suspended) state = "  (suspended: folder not found)";
            ToolStripMenuItem i = new ToolStripMenuItem(Words.Short(x.Name, 40) + (x.On ? "" : "  (off)") + state);
            ToolStripMenuItem on = new ToolStripMenuItem("On"); on.Checked = x.On; on.Click += delegate { if (!Ended) ToggleRoute(x); };
            i.DropDownItems.Add(on);
            i.DropDownItems.Add(Item("Edit...", delegate { EditRoute(x); }));
            i.DropDownItems.Add(Item("Open the folder", delegate { Shell.Open(x.Folder); }));
            i.DropDownItems.Add(Item("Close this route...", delegate { RemoveRoute(x); }));
            routesMenu.DropDownItems.Add(i);
        }
        if (Set.Routes.Count > 0) routesMenu.DropDownItems.Add(new ToolStripSeparator());
        routesMenu.DropDownItems.Add(Item("Open a new route...", AddRoute));
    }
    ToolStripMenuItem Item(string text, Action a) { ToolStripMenuItem i = new ToolStripMenuItem(text); i.Click += delegate { if (!Ended) a(); }; return i; }

    // Ctrl+Alt+Q: every Office program leaves.
    public void Quit() { if (Ended) return; if (Holder) Shell.BroadcastLeave(); End(); }
    static void Kill(Form f) { try { f.Close(); f.Dispose(); } catch (Exception) { } }
    public void End() {
        if (Ended || ending) return;
        ending = true; Ended = true; demo.Clear();
        Action[] steps = {
            delegate { if (Holder) Shell.UnregisterQuit(host.Handle); Holder = false; },
            delegate { foreach (SlipWindow w in new List<SlipWindow>(Windows.Values)) Kill(w); Windows.Clear(); },
            delegate { foreach (Watcher w in Desk.Watchers.ToArray()) Desk.Cancel(w); },
            delegate { List<Form> left = new List<Form>(); foreach (Form f in Application.OpenForms) if (f != host) left.Add(f); foreach (Form f in left) Kill(f); },
            delegate { Shell.Dispose(); },
            delegate { if (menu != null) menu.Dispose(); },
            delegate { host.Dispose(); } };
        foreach (Action s in steps) { try { s(); } catch (Exception) { } }
    }

    // A hidden top-level window (not message-only), so the Office leave broadcast reaches it.
    class Host : Form {
        readonly App a;
        // Never shown, so it has no taskbar button anyway. ShowInTaskbar = false would give it a hidden owner, and broadcasts skip owned windows.
        public Host(App app) { a = app; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; Location = new Point(-32000, -32000); Size = new Size(1, 1); }
        protected override void WndProc(ref Message m) {
            try {
                if (m.Msg == 0x312) { if (m.WParam.ToInt32() == 95) a.Quit(); return; }
                if (a.Shell != null && m.Msg == a.Shell.LeaveMessage && m.Msg != 0) { a.End(); return; }
            } catch (Exception) { a.End(); return; }
            base.WndProc(ref m);
        }
    }
}

static class Program {
    [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr v);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    static App app;
    static void Crash() { try { if (app != null) app.End(); } catch (Exception) { } Environment.Exit(1); }
    [STAThread]
    static void Main(string[] args) {
        try { if (!SetProcessDpiAwarenessContext((IntPtr)(-4))) SetProcessDPIAware(); } catch (Exception) { try { SetProcessDPIAware(); } catch (Exception) { } }
        Application.EnableVisualStyles(); OfficeIcon.UseForWindows();
        // Paths longer than 260 characters are listed instead of stopping a whole folder (needs .NET 4.6.2 or later, which Windows 10 and 11 have).
        try { AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false); AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false); } catch (Exception) { }
        // Installed before any window exists: any fault anywhere closes every window at once.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate { Crash(); };
        AppDomain.CurrentDomain.UnhandledException += delegate { Crash(); };
        string sw = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        if (sw == "/forget") {
            bool free; Mutex probe = new Mutex(true, @"Local\DispatchOffice", out free);
            if (!free) { MessageBox.Show("The Dispatch Office is open. Leave it first (Ctrl+Alt+Q), then forget.", App.Name); return; }
            App.Forget(RealShell.Dir);
            probe.ReleaseMutex(); probe.Dispose();
            MessageBox.Show("Your routes, the Manifest and the Office's settings have been shredded. Your files were not touched.", App.Name); return;
        }
        bool mine; Mutex one = new Mutex(true, @"Local\DispatchOffice", out mine);
        if (!mine) { MessageBox.Show("The Dispatch Office is already open.", App.Name); return; }
        RealShell shell = new RealShell();
        // The schedule only moves forward (daylight saving would stall a wall clock for an hour); the Manifest shows the wall clock.
        Stopwatch run = Stopwatch.StartNew(); MonoClock mono = new MonoClock(delegate { return DateTime.Now; }, delegate { return run.Elapsed; });
        app = new App(shell, mono.Now);
        if (!app.Start()) {
            shell.Dispose();
            MessageBox.Show("Ctrl+Alt+Q is in use by another program. The Dispatch Office will not start without a way out.", App.Name);
            return;
        }
        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 100;
        t.Tick += delegate { if (app.Ended) { t.Stop(); Application.ExitThread(); return; } try { app.Tick(); } catch (Exception) { app.End(); } };
        t.Start();
        if (sw == "/sample") app.Sample();
        else if (sw == "/demo") app.RunDemo();
        Application.Run();
        GC.KeepAlive(one);
    }
}
