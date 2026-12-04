using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Management;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

public class RealShell : IShell {
    public const string OfficeMutex = "Local\\OfficeOfUselessSoftware.QuitKey", OfficeLeave = "OfficeOfUselessSoftware.Leave";
    public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DispatchOffice"); } }
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
    [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr m, int type, out uint x, out uint y);

    NotifyIcon tray; SoundPlayer player; MemoryStream wav; Mutex office; readonly int leave;
    readonly RealFiles files = new RealFiles(); readonly RealProcs procs = new RealProcs();

    public RealShell() { leave = RegisterWindowMessage(OfficeLeave); }
    public List<Monitor> Monitors() {
        List<Monitor> l = new List<Monitor>();
        foreach (Screen s in Screen.AllScreens) {
            float scale = 1f;
            try { uint dx, dy; if (GetDpiForMonitor(MonitorFromPoint(new Point(s.Bounds.X + s.Bounds.Width / 2, s.Bounds.Y + s.Bounds.Height / 2), 2), 0, out dx, out dy) == 0) scale = dx / 96f; } catch (Exception) { }
            l.Add(new Monitor(s.Bounds, s.WorkingArea, scale, s.Primary));
        }
        return l;
    }
    public Point Offset { get { return Point.Empty; } }
    public bool MayActivate { get { return true; } }
    public bool RegisterQuit(IntPtr h) { return RegisterHotKey(h, 95, 0x4003, 0x51); }
    public void UnregisterQuit(IntPtr h) { UnregisterHotKey(h, 95); }
    public bool OfficeHolds() { Mutex m; if (Mutex.TryOpenExisting(OfficeMutex, out m)) { m.Dispose(); return true; } return false; }
    public void HoldOffice() { if (office == null) office = new Mutex(false, OfficeMutex); }
    public void BroadcastLeave() { PostMessage((IntPtr)0xFFFF, leave, IntPtr.Zero, IntPtr.Zero); }
    public int LeaveMessage { get { return leave; } }

    // Quiet Hours protocol v1: is the Department of Quiet Hours asking this program to keep quiet?
    // Never keeps a handle (a kept handle would keep the name alive after Quiet Hours exits) and never creates one.
    public bool Quiet() { return OfficeQuiet(App.Id); }
    public static bool OfficeQuiet(string id) {
        return Exists(@"Local\OfficeOfUselessSoftware.Quiet") || Exists(@"Local\OfficeOfUselessSoftware.Quiet." + id);
    }
    static bool Exists(string name) {
        Mutex m = null;
        try { return Mutex.TryOpenExisting(name, System.Security.AccessControl.MutexRights.Synchronize, out m); }
        catch (Exception) { return false; }
        finally { if (m != null) m.Dispose(); }
    }

    public void Play(byte[] d) {
        try { StopSound(); wav = new MemoryStream(d); player = new SoundPlayer(wav); player.Play(); } catch (Exception) { }
    }
    public void StopSound() { try { if (player != null) { player.Stop(); player.Dispose(); player = null; } } catch (Exception) { } }
    public void ShowTray(ContextMenuStrip menu, Icon icon, string tip) {
        if (tray == null) tray = new NotifyIcon();
        tray.Icon = icon; tray.Text = tip; tray.ContextMenuStrip = menu; tray.Visible = true;
    }
    public void TrayTip(string tip) { try { if (tray != null) tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip; } catch (Exception) { } }
    public string SettingsDir { get { return Dir; } }
    public IFiles Files { get { return files; } }
    public IProcs Procs { get { return procs; } }
    public bool Ask(string q, string title) { return MessageBox.Show(q, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes; }
    public void Tell(string text, string title) { MessageBox.Show(text, title); }
    public void Open(string path) { try { ProcessStartInfo p = new ProcessStartInfo(path); p.UseShellExecute = true; Process.Start(p); } catch (Exception) { } }
    public void Reveal(string path) { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch (Exception) { } }
    float Scale() { return Layout.Primary(Monitors()).Scale; }
    public Route EditRoute(Route start, bool named) {
        using (RouteForm f = new RouteForm(start, named, Scale())) { f.TopMost = true; return f.ShowDialog() == DialogResult.OK ? f.Result : null; }
    }
    public ProcInfo PickProgram(ProcGoal goal) {
        List<ProcInfo> l; Cursor.Current = Cursors.WaitCursor;
        try { l = procs.List(); } finally { Cursor.Current = Cursors.Default; }
        using (ProgramPicker f = new ProgramPicker(l, goal, Scale())) { f.TopMost = true; return f.ShowDialog() == DialogResult.OK ? f.Result : null; }
    }
    public void Dispose() {
        StopSound(); procs.Dispose();
        if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
        if (office != null) { office.Dispose(); office = null; }
    }
}

// The disk, read-only. Nothing here writes, moves or deletes.
public class RealFiles : IFiles {
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern uint GetLongPathName(string shortPath, System.Text.StringBuilder longPath, uint size);
    // Windows reports files under their long names, so a folder typed in its 8.3 short form is watched under its long name.
    public string Canonical(string dir) {
        try {
            string full = Path.GetFullPath(dir);
            System.Text.StringBuilder b = new System.Text.StringBuilder(1024);
            uint n = GetLongPathName(full, b, (uint)b.Capacity);
            return n > 0 && n < b.Capacity ? b.ToString() : full;
        } catch (Exception) { return dir; }
    }
    public DateTime WallNow() { return DateTime.UtcNow; }   // file times are compared in UTC: no daylight saving surprises
    public bool DirExists(string d) { try { return Directory.Exists(d); } catch (Exception) { return false; } }
    public List<FileStat> List(string dir, bool subdirs) {
        List<FileStat> l = new List<FileStat>();
        DirectoryInfo root = new DirectoryInfo(dir);
        if (!root.Exists) throw new DirectoryNotFoundException(dir);
        Stack<DirectoryInfo> todo = new Stack<DirectoryInfo>(); todo.Push(root);
        while (todo.Count > 0 && l.Count < 200000) {
            DirectoryInfo d = todo.Pop();
            try { foreach (FileInfo f in d.EnumerateFiles()) { FileStat s = new FileStat(); s.Path = f.FullName; s.Size = f.Length; s.Written = f.LastWriteTimeUtc; l.Add(s); } }
            catch (Exception) { if (d == root && !root.Exists) throw; }   // one unreadable entry (a path too long, say) costs only the rest of that folder
            if (!subdirs) continue;
            try { foreach (DirectoryInfo c in d.EnumerateDirectories()) if ((c.Attributes & FileAttributes.ReparsePoint) == 0) todo.Push(c); } catch (Exception) { }
        }
        return l;
    }
    public FileStat Stat(string path) {
        try {
            FileInfo f = new FileInfo(path); if (!f.Exists) return null;
            // The watcher sometimes reports a file by its 8.3 name; one file must have one name, or a rescan would deliver it twice.
            FileStat s = new FileStat(); s.Path = f.Name.IndexOf('~') >= 0 ? Canonical(f.FullName) : f.FullName; s.Size = f.Length; s.Written = f.LastWriteTimeUtc; return s;
        } catch (Exception) { return null; }
    }
    // Asks Windows for read access while refusing to share writing. That fails while any other program has the file open
    // for writing, which is how a render still in progress is told apart from a finished one. Nothing is read; the handle closes at once.
    public bool WriterGone(string path) {
        try { using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; }
        catch (UnauthorizedAccessException) { return true; }   // cannot be checked: the 15 s of stillness has to do
        catch (Exception) { return false; }
    }
    public IDisposable Watch(string dir, bool subdirs, Action<string> changed, Action overflow) {
        FileSystemWatcher w = new FileSystemWatcher(dir);
        w.IncludeSubdirectories = subdirs; w.InternalBufferSize = 65536;
        w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite;
        w.Created += delegate(object o, FileSystemEventArgs e) { changed(e.FullPath); };
        w.Changed += delegate(object o, FileSystemEventArgs e) { changed(e.FullPath); };
        w.Deleted += delegate(object o, FileSystemEventArgs e) { changed(e.FullPath); };
        w.Renamed += delegate(object o, RenamedEventArgs e) { changed(e.OldFullPath); changed(e.FullPath); };
        w.Error += delegate { overflow(); };
        w.EnableRaisingEvents = true;
        return w;
    }
}

// Running programs, read-only: their CPU time, their GPU use (Windows' "GPU Engine" counters) and whether they still run.
public class RealProcs : IProcs, IDisposable {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PE32 { public uint dwSize, cntUsage, th32ProcessID; public IntPtr th32DefaultHeapID; public uint th32ModuleID, cntThreads, th32ParentProcessID; public int pcPriClassBase; public uint dwFlags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile; }
    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref PE32 e);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref PE32 e);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    public int Cores { get { return Environment.ProcessorCount; } }
    readonly object gate = new object();
    Dictionary<int, double> gpu;          // percent by PID, from the sampler thread; null until the first two readings
    bool gpuMissing; System.Threading.Timer sampler; DateTime lastAsked;
    readonly Dictionary<string, CounterSample> prev = new Dictionary<string, CounterSample>();

    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(IntPtr h, uint ms);
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int n);

    // One cheap look at a process: when it started, its CPU time so far, and whether it still runs. False if it cannot be opened.
    static bool Times(int pid, out DateTime started, out TimeSpan cpu, out bool running) {
        started = DateTime.MinValue; cpu = TimeSpan.Zero; running = false;
        IntPtr h = OpenProcess(0x1000 | 0x00100000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION and SYNCHRONIZE: read-only
        if (h == IntPtr.Zero) return false;
        try {
            long c, e, k, u;
            if (!GetProcessTimes(h, out c, out e, out k, out u)) return false;
            started = DateTime.FromFileTime(c); cpu = TimeSpan.FromTicks(k + u);
            running = WaitForSingleObject(h, 0) == 0x102;   // WAIT_TIMEOUT: still running (an exit code of 259 cannot fool this)
            return true;
        } finally { CloseHandle(h); }
    }
    class Entry { public int Pid, Parent; public string Exe; }
    static List<Entry> Snapshot() {
        List<Entry> l = new List<Entry>();
        IntPtr h = CreateToolhelp32Snapshot(2, 0);
        if (h == IntPtr.Zero || h == (IntPtr)(-1)) return l;
        try {
            PE32 e = new PE32(); e.dwSize = (uint)Marshal.SizeOf(typeof(PE32));
            if (Process32FirstW(h, ref e))
                do { Entry x = new Entry(); x.Pid = (int)e.th32ProcessID; x.Parent = (int)e.th32ParentProcessID; x.Exe = e.szExeFile ?? ""; l.Add(x); }
                while (Process32NextW(h, ref e));
        } finally { CloseHandle(h); }
        return l;
    }

    // Every running program we may watch (ones we can open), with CPU use over a short look and a window title if it has one.
    public List<ProcInfo> List() {
        Dictionary<int, string> cmd = new Dictionary<int, string>();
        try {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process"))
                foreach (ManagementObject o in s.Get()) { try { object c = o["CommandLine"]; cmd[Convert.ToInt32(o["ProcessId"])] = c == null ? "" : c.ToString(); } finally { o.Dispose(); } }
        } catch (Exception) { }
        Dictionary<int, string> titles = new Dictionary<int, string>();
        try {
            EnumWindows(delegate(IntPtr w, IntPtr l) {
                uint pid; GetWindowThreadProcessId(w, out pid);
                if (!titles.ContainsKey((int)pid) && IsWindowVisible(w)) { System.Text.StringBuilder b = new System.Text.StringBuilder(256); if (GetWindowText(w, b, 256) > 0) titles[(int)pid] = b.ToString(); }
                return true;
            }, IntPtr.Zero);
        } catch (Exception) { }
        int me = Process.GetCurrentProcess().Id;
        List<Entry> all = Snapshot();
        Dictionary<int, TimeSpan> t0 = new Dictionary<int, TimeSpan>();
        foreach (Entry e in all) { DateTime st; TimeSpan c; bool run; if (Times(e.Pid, out st, out c, out run) && run) t0[e.Pid] = c; }
        Stopwatch sw = Stopwatch.StartNew(); Thread.Sleep(400); double secs = sw.Elapsed.TotalSeconds;
        List<ProcInfo> l2 = new List<ProcInfo>();
        foreach (Entry e in all) {
            if (e.Pid == me || e.Pid <= 4 || !t0.ContainsKey(e.Pid)) continue;
            DateTime st; TimeSpan c; bool run;
            if (!Times(e.Pid, out st, out c, out run) || !run) continue;
            ProcInfo i = new ProcInfo(); i.Pid = e.Pid; i.Started = st; i.Name = e.Exe;
            string t; if (titles.TryGetValue(e.Pid, out t)) i.Title = t;
            string cl; if (cmd.TryGetValue(e.Pid, out cl)) i.CommandLine = cl;
            i.Cpu = Math.Max(0, (c - t0[e.Pid]).TotalSeconds) / (secs * Cores) * 100.0;   // the list shows share of the whole PC, like Task Manager
            l2.Add(i);
        }
        return l2;
    }

    public ProcSample Sample(int pid, DateTime started) {
        ProcSample s = new ProcSample();
        if (!Same(pid, started)) { s.Exited = true; return s; }
        lastAsked = DateTime.UtcNow; StartSampler();
        List<int> tree = Tree(pid, started);
        TimeSpan cpu = TimeSpan.Zero;
        foreach (int id in tree) { DateTime st; TimeSpan c; bool run; if (Times(id, out st, out c, out run)) cpu += c; }
        s.Cpu = cpu;
        lock (gate) {
            if (gpu != null) {
                s.GpuKnown = true; double g = 0; foreach (int id in tree) { double v; if (gpu.TryGetValue(id, out v)) g += v; }
                s.Gpu = Math.Min(100, g);
            }
        }
        return s;
    }
    // Still the same program: running, and started when the one we were given started (a reused PID is someone else).
    static bool Same(int pid, DateTime started) {
        DateTime st; TimeSpan c; bool run;
        return Times(pid, out st, out c, out run) && run && Math.Abs((st - started).TotalSeconds) < 1;
    }
    // The program and everything it started (and they started), born after it, so a reused PID never sneaks in.
    static List<int> Tree(int root, DateTime started) {
        List<int> l = new List<int> { root };
        Dictionary<int, List<int>> kids = new Dictionary<int, List<int>>();
        foreach (Entry e in Snapshot()) { if (e.Pid == e.Parent) continue; List<int> k; if (!kids.TryGetValue(e.Parent, out k)) kids[e.Parent] = k = new List<int>(); k.Add(e.Pid); }
        for (int i = 0; i < l.Count && l.Count < 500; i++) {
            List<int> k; if (!kids.TryGetValue(l[i], out k)) continue;
            foreach (int c in k) {
                if (l.Contains(c)) continue;
                DateTime st; TimeSpan cpu; bool run;
                if (Times(c, out st, out cpu, out run) && st >= started.AddSeconds(-1)) l.Add(c);
            }
        }
        return l;
    }

    // GPU readings off the window thread: the first read of the counters can take seconds.
    void StartSampler() {
        lock (gate) { if (sampler != null || gpuMissing) return; sampler = new System.Threading.Timer(delegate { ReadGpu(); }, null, 0, 5000); }
    }
    void ReadGpu() {
        if ((DateTime.UtcNow - lastAsked).TotalSeconds > 30) { lock (gate) { if (sampler != null) { sampler.Dispose(); sampler = null; } gpu = null; prev.Clear(); } return; }
        try {
            if (!PerformanceCounterCategory.Exists("GPU Engine")) { lock (gate) gpuMissing = true; return; }
            InstanceDataCollectionCollection all = new PerformanceCounterCategory("GPU Engine").ReadCategory();
            InstanceDataCollection util = all["utilization percentage"];
            if (util == null) { lock (gate) gpuMissing = true; return; }
            Dictionary<int, double> by = new Dictionary<int, double>(); bool any = false;
            lock (gate) {
                Dictionary<string, CounterSample> seen = new Dictionary<string, CounterSample>();
                foreach (InstanceData d in util.Values) {
                    string n = d.InstanceName; seen[n] = d.Sample;
                    CounterSample old; if (!prev.TryGetValue(n, out old)) continue;
                    any = true;
                    int pid = PidOf(n); if (pid <= 0) continue;
                    double v = CounterSample.Calculate(old, d.Sample);
                    if (v > 0 && !double.IsNaN(v)) { double t; by.TryGetValue(pid, out t); by[pid] = t + v; }
                }
                prev.Clear(); foreach (KeyValuePair<string, CounterSample> k in seen) prev[k.Key] = k.Value;
                if (any) gpu = by;
            }
        } catch (Exception) { }
    }
    static int PidOf(string instance) {
        if (!instance.StartsWith("pid_")) return -1;
        int end = instance.IndexOf('_', 4); int pid;
        return end > 4 && int.TryParse(instance.Substring(4, end - 4), out pid) ? pid : -1;
    }
    public void Dispose() { lock (gate) { if (sampler != null) { sampler.Dispose(); sampler = null; } } }
}
