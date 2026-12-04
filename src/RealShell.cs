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
    public bool DirExists(string d) { try { return Directory.Exists(d); } catch (Exception) { return false; } }
    public List<FileStat> List(string dir, bool subdirs) {
        List<FileStat> l = new List<FileStat>();
        DirectoryInfo root = new DirectoryInfo(dir);
        if (!root.Exists) throw new DirectoryNotFoundException(dir);
        Stack<DirectoryInfo> todo = new Stack<DirectoryInfo>(); todo.Push(root);
        while (todo.Count > 0 && l.Count < 200000) {
            DirectoryInfo d = todo.Pop();
            try { foreach (FileInfo f in d.EnumerateFiles()) { FileStat s = new FileStat(); s.Path = f.FullName; s.Size = f.Length; s.Written = f.LastWriteTimeUtc.ToLocalTime(); l.Add(s); } }
            catch (Exception) { if (d == root) throw; }
            if (!subdirs) continue;
            try { foreach (DirectoryInfo c in d.EnumerateDirectories()) if ((c.Attributes & FileAttributes.ReparsePoint) == 0) todo.Push(c); } catch (Exception) { }
        }
        return l;
    }
    public FileStat Stat(string path) {
        try {
            FileInfo f = new FileInfo(path); if (!f.Exists) return null;
            FileStat s = new FileStat(); s.Path = f.FullName; s.Size = f.Length; s.Written = f.LastWriteTimeUtc.ToLocalTime(); return s;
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

    // Every running program we may watch (ones whose start time we can read), with CPU use over a short look.
    public List<ProcInfo> List() {
        Dictionary<int, string> cmd = new Dictionary<int, string>();
        try {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process"))
                foreach (ManagementObject o in s.Get()) { try { object c = o["CommandLine"]; cmd[Convert.ToInt32(o["ProcessId"])] = c == null ? "" : c.ToString(); } finally { o.Dispose(); } }
        } catch (Exception) { }
        Process[] ps = Process.GetProcesses(); int me = Process.GetCurrentProcess().Id;
        Dictionary<int, TimeSpan> t0 = new Dictionary<int, TimeSpan>();
        foreach (Process p in ps) { try { t0[p.Id] = p.TotalProcessorTime; } catch (Exception) { } }
        Stopwatch sw = Stopwatch.StartNew(); Thread.Sleep(400); double secs = sw.Elapsed.TotalSeconds;
        List<ProcInfo> l = new List<ProcInfo>();
        foreach (Process p in ps) {
            try {
                if (p.Id == me || p.Id == 0 || p.Id == 4) continue;
                ProcInfo i = new ProcInfo(); i.Pid = p.Id; i.Started = p.StartTime; i.Name = p.ProcessName + ".exe";
                try { i.Title = p.MainWindowTitle ?? ""; } catch (Exception) { }
                string c; if (cmd.TryGetValue(p.Id, out c)) i.CommandLine = c;
                TimeSpan a; if (t0.TryGetValue(p.Id, out a)) i.Cpu = Math.Max(0, (p.TotalProcessorTime - a).TotalSeconds) / (secs * Cores) * 100.0;
                l.Add(i);
            } catch (Exception) { }
            finally { p.Dispose(); }
        }
        return l;
    }

    public ProcSample Sample(int pid, DateTime started) {
        ProcSample s = new ProcSample();
        if (!Same(pid, started)) { s.Exited = true; return s; }
        lastAsked = DateTime.UtcNow; StartSampler();
        List<int> tree = Tree(pid, started);
        TimeSpan cpu = TimeSpan.Zero;
        foreach (int id in tree) { try { using (Process p = Process.GetProcessById(id)) cpu += p.TotalProcessorTime; } catch (Exception) { } }
        s.Cpu = cpu;
        lock (gate) {
            if (gpu != null) {
                s.GpuKnown = true; double g = 0; foreach (int id in tree) { double v; if (gpu.TryGetValue(id, out v)) g += v; }
                s.Gpu = Math.Min(100, g);
            }
        }
        return s;
    }
    static bool Same(int pid, DateTime started) {
        try { using (Process p = Process.GetProcessById(pid)) return !p.HasExited && Math.Abs((p.StartTime - started).TotalSeconds) < 1; }
        catch (Exception) { return false; }
    }
    // The program and everything it started (and they started), born after it, so a reused PID never sneaks in.
    static List<int> Tree(int root, DateTime started) {
        List<int> l = new List<int> { root };
        Dictionary<int, List<int>> kids = new Dictionary<int, List<int>>();
        IntPtr h = CreateToolhelp32Snapshot(2, 0);
        if (h == IntPtr.Zero || h == (IntPtr)(-1)) return l;
        try {
            PE32 e = new PE32(); e.dwSize = (uint)Marshal.SizeOf(typeof(PE32));
            if (Process32FirstW(h, ref e))
                do { int par = (int)e.th32ParentProcessID, id = (int)e.th32ProcessID; if (id == par) continue; List<int> k; if (!kids.TryGetValue(par, out k)) kids[par] = k = new List<int>(); k.Add(id); }
                while (Process32NextW(h, ref e));
        } finally { CloseHandle(h); }
        for (int i = 0; i < l.Count && l.Count < 500; i++) {
            List<int> k; if (!kids.TryGetValue(l[i], out k)) continue;
            foreach (int c in k) {
                if (l.Contains(c)) continue;
                try { using (Process p = Process.GetProcessById(c)) if (p.StartTime >= started.AddSeconds(-1)) l.Add(c); } catch (Exception) { }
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
