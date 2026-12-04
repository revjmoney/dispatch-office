using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A pretend PC: Rev's two monitors, a pretend disk and programs, every window far off-screen, and no sound.
class FakeShell : IShell {
    public List<Monitor> Mons = new List<Monitor> {
        new Monitor(new Rectangle(-1360, 0, 1360, 768), new Rectangle(-1360, 0, 1360, 768), 1f, false),
        new Monitor(new Rectangle(0, 0, 1920, 1080), new Rectangle(0, 0, 1920, 1080), 1.25f, true) };
    public FakeFiles F = new FakeFiles(); public FakeProcs P = new FakeProcs();
    public bool QuitFree = true, OfficeHeld, Disposed, Answer = true, IsQuiet;
    public int QuitHeld, Broadcasts, Held, Stops, Asked; public List<byte[]> Played = new List<byte[]>();
    public string Dir, Tip = "", Opened, Revealed; public ContextMenuStrip Menu;
    public Route NextRoute; public ProcInfo NextProgram; public int Edits, Picks;
    public FakeShell() { F.Now = delegate { return Tests.Clock; }; P.Now = delegate { return Tests.Clock; }; }
    public List<Monitor> Monitors() { return new List<Monitor>(Mons); }
    public Point Offset { get { return new Point(-30000, -30000); } }
    public bool MayActivate { get { return false; } }
    public bool RegisterQuit(IntPtr h) { if (QuitFree) QuitHeld++; return QuitFree; }
    public void UnregisterQuit(IntPtr h) { QuitHeld--; }
    public bool OfficeHolds() { return OfficeHeld; }
    public void HoldOffice() { Held++; }
    public void BroadcastLeave() { Broadcasts++; }
    public int LeaveMessage { get { return 0xC0DE; } }
    public bool Quiet() { return IsQuiet; }
    public void Play(byte[] w) { Played.Add(w); }
    public void StopSound() { Stops++; }
    public void ShowTray(ContextMenuStrip m, Icon i, string t) { Menu = m; }
    public void TrayTip(string t) { Tip = t; }
    public string SettingsDir { get { return Dir; } }
    public IFiles Files { get { return F; } }
    public IProcs Procs { get { return P; } }
    public Action DuringAsk;   // something that happens while the question is on screen (Ctrl+Alt+Q pressed)
    public bool Ask(string q, string t) { Asked++; if (DuringAsk != null) { Action a = DuringAsk; DuringAsk = null; a(); } return Answer; }
    public void Tell(string q, string t) { }
    public void Open(string u) { Opened = u; }
    public void Reveal(string u) { Revealed = u; }
    public Route EditRoute(Route start, bool named) { Edits++; Route r = NextRoute; NextRoute = null; return r; }
    public ProcInfo PickProgram(ProcGoal g) { Picks++; return NextProgram; }
    public void Dispose() { Disposed = true; }
}

static partial class Tests {
    public static DateTime Clock { get { return clock; } }
    static int dirs;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);

    class Rig {
        public FakeShell S = new FakeShell(); public App A;
        public Rig() { S.Dir = Path.Combine(root, "app" + (++dirs)); }
        public Rig Go() { A = new App(S, delegate { return clock; }); Ok(A.Start(), "starts"); return this; }
        public void Run(double sec) { for (double i = 0; i < sec - 1e-9; i += 0.1) { clock = clock.AddSeconds(0.1); A.Tick(); Application.DoEvents(); } }
        public Rig WithRoute(string name, string folder) {
            Settings s = Settings.Load(S.Dir); Route r = new Route(); r.Name = name; r.Folder = folder; s.Routes.Add(r); s.Save(); return this;
        }
        public void Gone(string what) {
            Ok(A.Ended && S.QuitHeld == 0 && S.Disposed, what + ": ended, key released");
            Application.DoEvents(); Ok(Application.OpenForms.Count == 0, what + ": no window left (" + Application.OpenForms.Count + ")");
        }
        public void Close() { if (!A.Ended) A.End(); Application.DoEvents(); }
        public SlipWindow Only() { foreach (SlipWindow w in A.Windows.Values) return w; return null; }
    }
    static Route NewRoute(string name, string folder) { Route r = new Route(); r.Name = name; r.Folder = folder; return r; }

    static void AppTests() {
        const string D = @"D:\ComfyUI\output", R = @"F:\renders";

        // Start, quit key, leave.
        Rig g = new Rig().Go();
        Ok(g.A.Holder && g.S.QuitHeld == 1 && g.S.Held == 1 && g.S.Menu != null, "holds Ctrl+Alt+Q and the Office mutex, tray shown");
        Ok(g.S.Tip == "Dispatch Office: 0 routes, 0 dispatches pending", "tooltip (" + g.S.Tip + ")");
        SendMessage(g.A.HostHandle, 0xC0DE, IntPtr.Zero, IntPtr.Zero); g.Gone("leave broadcast");
        Rig lst = new Rig(); lst.S.QuitFree = false; lst.S.OfficeHeld = true; lst.Go();
        Ok(!lst.A.Holder && lst.S.Held == 0, "listener when another Office program holds the key");
        lst.S.QuitFree = true; lst.Run(5.2); Ok(lst.A.Holder, "listener takes the key over when it frees up"); lst.Close();
        Rig no = new Rig(); no.S.QuitFree = false; no.A = new App(no.S, delegate { return clock; });
        Ok(!no.A.Start() && no.A.Ended, "refuses to start without a way out");

        // A route from the settings delivers: slip top right of the primary monitor, one bell, a Manifest line.
        Rig a = new Rig().WithRoute("ComfyUI", D).Go();
        Ok(a.A.Desk.Watchers.Count == 1 && a.S.Tip.StartsWith("Dispatch Office: 1 route,"), "saved route watched on start");
        a.S.F.Write(D + @"\ComfyUI_00001_.png", 1300000); a.Run(16);
        SlipWindow w = a.Only();
        Ok(a.A.Windows.Count == 1 && a.S.Played.Count == 1, "one slip, one bell");
        Ok(w != null && w.Bounds.Right == 1920 - 15 - 30000 && w.Bounds.Top == 15 - 30000, "top right of the primary work area (" + (w == null ? "" : w.Bounds.ToString()) + ")");
        Ok(w != null && w.NoActivate && Form.ActiveForm != w, "slip never activates");
        Ok(a.A.Man.Lines.Count == 1 && a.A.Man.Lines[0].Contains("ComfyUI_00001_.png") && a.A.Man.Lines[0].Contains("[ComfyUI]"), "Manifest line");
        Ok(a.A.Set.Slips == 1 && Settings.Load(a.S.Dir).Slips == 1, "slip counter saved");
        w.OpenClicked(); Ok(a.S.Opened == D + @"\ComfyUI_00001_.png", "Open opens the file");
        w.RevealClicked(); Ok(a.S.Revealed == D + @"\ComfyUI_00001_.png", "Show in folder reveals it");
        // A batch grows the slip without another bell.
        a.S.F.Write(D + @"\ComfyUI_00002_.png", 1300000); a.Run(16);
        Ok(a.A.Windows.Count == 1 && w.Slip.Items.Count == 2 && a.S.Played.Count == 1 && a.A.Man.Lines.Count == 2, "batch: same slip, no second bell, logged");
        // The bell repeats after 2 minutes; signing stops it.
        a.Run(110); Ok(a.S.Played.Count == 2, "repeat at 2 minutes (" + a.S.Played.Count + ")");
        w.Signed(); a.Run(0.2); Ok(a.A.Windows.Count == 0 && a.A.Desk.Open.Count == 0 && w.IsDisposed, "signed: slip gone");
        a.Run(600); Ok(a.S.Played.Count == 2, "no more bells after signing");
        // Two slips stack downward.
        a.A.AddRoute(); Ok(a.S.Edits == 1 && a.A.Set.Routes.Count == 1, "cancelled add changes nothing");
        a.S.NextRoute = NewRoute("Renders", R); a.A.AddRoute();
        Ok(a.A.Set.Routes.Count == 2 && Settings.Load(a.S.Dir).Routes.Count == 2 && a.A.Desk.Watchers.Count == 2, "route added, saved and watched");
        a.S.F.Write(D + @"\x.png", 10); a.Run(5); a.S.F.Write(R + @"\film.mp4", 10); a.Run(16);
        List<SlipWindow> two = new List<SlipWindow>(a.A.Windows.Values);
        Ok(two.Count == 2 && (two[1].Top >= two[0].Bottom || two[0].Top >= two[1].Bottom), "slips stack without overlapping");
        foreach (Slip s in a.A.Desk.Open.ToArray()) a.A.Sign(s); a.Run(0.2);
        // Mute: slips still show, no bell.
        a.A.Set.Mute = true; a.S.F.Write(D + @"\muted.png", 10); int before = a.S.Played.Count; a.Run(16);
        Ok(a.A.Windows.Count == 1 && a.S.Played.Count == before, "mute: slip, no bell");
        a.A.Sign(a.A.Desk.Open[0]); a.Run(0.2); a.A.Set.Mute = false;
        // Route edits and removal.
        Route ren = a.A.Set.Routes[1]; a.S.NextRoute = NewRoute("Video renders", R); a.A.EditRoute(ren);
        Ok(a.A.Set.Routes[1].Name == "Video renders" && a.A.Desk.Watchers.Count == 2, "route edited");
        a.A.ToggleRoute(a.A.Set.Routes[1]); Ok(a.A.Desk.Watchers.Count == 1 && !Settings.Load(a.S.Dir).Routes[1].On, "route switched off");
        a.S.Answer = false; a.A.RemoveRoute(a.A.Set.Routes[1]); Ok(a.A.Set.Routes.Count == 2, "removal needs a yes");
        a.S.Answer = true; a.A.RemoveRoute(a.A.Set.Routes[1]); Ok(a.A.Set.Routes.Count == 1, "route removed");
        a.A.FillRoutes(); a.A.FillPending(); Ok(true, "menus build");

        // One-offs.
        a.S.NextRoute = NewRoute("", R); Watcher fw = a.A.DispatchFolder();
        Ok(fw != null && fw.OneOff && a.S.Tip.Contains("1 dispatch pending"), "folder dispatch armed (" + a.S.Tip + ")");
        a.S.F.Write(R + @"\final.mp4", 99); a.Run(50);
        Ok(!a.A.Desk.Watchers.Contains(fw) && a.A.Windows.Count == 1 && a.S.Tip.Contains("0 dispatches pending"), "folder dispatch delivered and ended");
        a.A.Sign(a.A.Desk.Open[0]); a.Run(0.2);
        a.S.NextProgram = a.S.P.Add(4120, "node.exe", "node render"); Watcher pw = a.A.DispatchProgram(ProcGoal.Closed);
        a.Run(6); a.S.P.All[4120].Exited = true; a.Run(6);
        Ok(pw != null && a.A.Windows.Count == 1 && !a.Only().Slip.Items[0].Program.Equals("") && a.A.Man.Lines[a.A.Man.Lines.Count - 1].Contains("node.exe (PID 4120) has closed"), "program dispatch delivered and logged");
        a.A.Sign(a.A.Desk.Open[0]); a.Run(0.2);
        a.S.NextRoute = NewRoute("", R); Watcher cw = a.A.DispatchFolder(); a.A.CancelDispatch(cw); Ok(!a.A.Desk.Watchers.Contains(cw), "dispatch cancelled");

        // Quiet hours: no window, no bell, logged and held; one slip 2 minutes after quiet ends.
        a.S.IsQuiet = true; a.Run(1.2); before = a.S.Played.Count; int lines = a.A.Man.Lines.Count;
        a.S.F.Write(D + @"\q1.png", 10); a.Run(5); a.S.F.Write(D + @"\q2.png", 10); a.Run(40); a.S.F.Write(D + @"\q3.png", 10); a.Run(20);
        Ok(a.A.Windows.Count == 0 && a.S.Played.Count == before && a.A.Man.Lines.Count == lines + 3 && a.A.HeldBack.Count == 3, "quiet: nothing shown or rung, all logged and held");
        Ok(a.S.Tip.Contains("3 held"), "tooltip says held (" + a.S.Tip + ")");
        a.Run(300); Ok(a.A.Windows.Count == 0 && a.S.Played.Count == before, "still quiet: still nothing");
        a.S.IsQuiet = false; a.Run(110); Ok(a.A.Windows.Count == 0, "not before 2 minutes after quiet ends");
        a.Run(12); Ok(a.A.Windows.Count == 1 && a.Only().Slip.Held && a.Only().Slip.Items.Count == 3 && a.S.Played.Count == before + 1, "one held slip, one bell");
        a.A.Sign(a.A.Desk.Open[0]); a.Run(0.2);
        // A slip already showing when quiet starts may stay, but its repeats are skipped.
        a.S.F.Write(D + @"\pre.png", 10); a.Run(16); before = a.S.Played.Count; a.S.IsQuiet = true; a.Run(300);
        Ok(a.A.Windows.Count == 1 && a.S.Played.Count == before, "quiet skips repeats of a slip already showing");
        a.S.IsQuiet = false; a.A.Sign(a.A.Desk.Open[0]); a.Run(1.2);
        // Prompted things run even when quiet.
        a.S.IsQuiet = true; a.Run(1.2); before = a.S.Played.Count; a.A.Sample(); a.Run(0.3);
        Ok(a.A.Windows.Count == 1 && a.Only().Slip.Sample && a.S.Played.Count == before + 1, "a sample slip shows and rings even when quiet");
        Ok(a.A.Man.Lines.Count == lines + 4, "samples are not logged");
        a.A.Sign(a.A.Desk.Open[0]); a.S.IsQuiet = false; a.Run(300); Ok(a.S.Played.Count == before + 1, "a signed sample never rings again");
        a.A.Sample(); a.Run(600); Ok(a.S.Played.Count == before + 2, "an unsigned sample does not repeat"); a.A.Sign(a.A.Desk.Open[0]); a.Run(0.2);

        // Leaving while a question is open: answering Yes afterwards changes nothing.
        Rig lv = new Rig().WithRoute("A", D).Go();
        lv.S.DuringAsk = delegate { lv.A.Quit(); }; lv.A.RemoveRoute(lv.A.Set.Routes[0]);
        Ok(lv.A.Ended && Settings.Load(lv.S.Dir).Routes.Count == 1 && lv.S.F.Touches.Count == 0, "Yes after leaving: the route stays, nothing watched again");

        // Demo, Manifest window, forget, quit.
        a.A.RunDemo(); a.Run(13); Ok(a.A.Windows.Count == 4, "demo shows four slips (" + a.A.Windows.Count + ")");
        a.A.ShowManifest(); Ok(a.A.ManifestWin != null && a.A.ManifestWin.Visible, "Manifest window");
        a.A.Forget(); Ok(!Directory.Exists(a.S.Dir) || Settings.Load(a.S.Dir).Routes.Count == 0, "forget deletes routes");
        Ok(a.A.Man.Lines.Count == 0 && a.A.Desk.Watchers.Count == 0, "forget clears the Manifest and the route watch");
        a.A.Quit(); Ok(a.S.Broadcasts == 1, "Ctrl+Alt+Q tells the others"); a.Gone("quit");
        Ok(a.S.F.Watches > 0 && a.S.F.Touches.Count == 0, "every folder watch stopped");
    }
}
