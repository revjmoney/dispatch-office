using System;
using System.Collections.Generic;
using System.IO;

public class FileStat {
    public string Path; public long Size; public DateTime Written;
    public DateTime FirstSeen;   // set by FolderWatch: when Dispatch first noticed it
}

// The disk, as Dispatch sees it: read-only. Tests use a fake.
public interface IFiles {
    DateTime WallNow();                                // the disk's clock, for comparing with FileStat.Written
    string Canonical(string dir);                      // the folder's full, long name (never its 8.3 short name)
    bool DirExists(string dir);
    List<FileStat> List(string dir, bool subdirs);     // may throw if the folder is gone
    FileStat Stat(string path);                        // null when there is no such file
    bool WriterGone(string path);                      // true when nobody holds it open for writing
    IDisposable Watch(string dir, bool subdirs, Action<string> changed, Action overflow);   // callbacks on any thread
}

public static class Files {
    public const double SettleSeconds = 15, CheckSeconds = 1, RescanSeconds = 300, RetrySeconds = 30;
    static readonly string[] temp = { ".tmp", ".part", ".partial", ".crdownload", ".download" };
    public static bool Temporary(string name) {
        string n = System.IO.Path.GetFileName(name ?? "");
        if (n.Length == 0 || n.StartsWith("~") || n.StartsWith(".")) return true;
        string l = n.ToLowerInvariant();
        foreach (string t in temp) if (l.EndsWith(t)) return true;
        return false;
    }
    public static bool Wanted(string name, List<string> types) {
        if (types == null || types.Count == 0) return true;
        string e = System.IO.Path.GetExtension(name ?? "").ToLowerInvariant();
        return types.Contains(e);
    }
}

// One folder, watched for files that arrive and then sit still with nobody writing to them.
// Listing the folder (which can be slow: a big tree, a sleeping network drive) happens on a background thread.
public class FolderWatch : IDisposable {
    public static Action<Action> Background = delegate(Action a) { System.Threading.ThreadPool.QueueUserWorkItem(delegate { a(); }); };
    public const double GiveUpMinutes = 30;
    class Cand { public long Size; public DateTime Written, Still, FirstSeen; }
    struct Sig { public long Size; public DateTime Written; public Sig(long s, DateTime w) { Size = s; Written = w; } }
    class Job { public bool Begin, Done, Missing; public TimeSpan LookBack; public DateTime Started, Wall; public List<FileStat> All; }

    public readonly string Dir; public readonly bool Subdirs; public readonly List<string> Types;
    public bool Suspended { get; private set; }
    public int Waiting { get { return cands.Count; } }

    readonly IFiles files;
    readonly Dictionary<string, Sig> known = new Dictionary<string, Sig>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Cand> cands = new Dictionary<string, Cand>(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly object gate = new object();
    volatile bool errored;
    IDisposable watch; Job job; bool ready, disposed, rescanWanted;
    DateTime nextCheck, nextRescan, nextRetry, armed;

    public FolderWatch(IFiles f, string dir, bool subdirs, List<string> types, DateTime now, TimeSpan lookBack) {
        files = f; string c = dir; try { c = f.Canonical(dir) ?? dir; } catch (Exception) { }
        Dir = c.TrimEnd('/', System.IO.Path.DirectorySeparatorChar); Subdirs = subdirs; Types = types ?? new List<string>();
        Start(true, now, lookBack);
        Finish(now);   // when the job ran at once (tests), take its result now
    }

    void Start(bool begin, DateTime now, TimeSpan lookBack) {
        Job j = new Job(); j.Begin = begin; j.LookBack = lookBack; j.Started = now; job = j;
        try { j.Wall = files.WallNow(); } catch (Exception) { j.Wall = DateTime.MinValue; }
        IFiles fs = files; string d = Dir; bool sub = Subdirs;
        Background(delegate {
            bool missing = false; List<FileStat> all = null;
            try { if (!fs.DirExists(d)) missing = true; else all = fs.List(d, sub); }
            catch (Exception) { try { missing = !fs.DirExists(d); } catch (Exception) { missing = true; } }
            lock (j) { j.Missing = missing; j.All = all; j.Done = true; }
        });
    }
    void Finish(DateTime now) {
        Job j = job; if (j == null) return;
        bool done, missing; List<FileStat> all;
        lock (j) { done = j.Done; missing = j.Missing; all = j.All; }
        if (!done) return;
        job = null;
        if (disposed) return;
        if (missing) { Suspend(now); return; }
        if (all == null) return;   // could not be listed this time; try again later
        if (j.Begin) Baseline(all, j, now); else Rescan(all, j, now);
    }

    // Everything already there is known; with a look back, recently written files are still in the running.
    void Baseline(List<FileStat> all, Job j, DateTime now) {
        known.Clear(); cands.Clear();
        foreach (FileStat s in all) {
            if (j.LookBack > TimeSpan.Zero && s.Written >= j.Wall - j.LookBack && Counts(s.Path)) Add(s, now);
            else known[s.Path] = new Sig(s.Size, s.Written);
        }
        Rewatch();
        armed = j.Wall; ready = true; Suspended = false;
        nextCheck = now; nextRescan = now.AddSeconds(Files.RescanSeconds);
    }
    void Rewatch() {
        if (watch != null) { try { watch.Dispose(); } catch (Exception) { } watch = null; }
        try { watch = files.Watch(Dir, Subdirs, Touch, Overflow); } catch (Exception) { watch = null; rescanWanted = true; }
    }

    public void Touch(string path) { if (path == null) return; lock (gate) touched.Add(path); }
    public void Overflow() { errored = true; }   // an overflow or a broken watcher: make it again and look for ourselves

    bool Counts(string path) {
        if (Files.Temporary(path) || !Files.Wanted(path, Types)) return false;
        string p = Dir + System.IO.Path.DirectorySeparatorChar;
        if (!path.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return false;
        return Subdirs || path.IndexOf(System.IO.Path.DirectorySeparatorChar, p.Length) < 0;
    }
    void Add(FileStat s, DateTime now) {
        Cand c = new Cand(); c.Size = s.Size; c.Written = s.Written; c.Still = now; c.FirstSeen = now; cands[s.Path] = c;
    }
    // A file seen (by an event or a rescan): a candidate if it is new or different from what was delivered or known.
    void Saw(FileStat s, DateTime now) {
        if (s == null || !Counts(s.Path)) return;
        Sig k; if (known.TryGetValue(s.Path, out k) && k.Size == s.Size && k.Written == s.Written) return;
        Cand c; if (cands.TryGetValue(s.Path, out c)) { if (c.Size != s.Size || c.Written != s.Written) { c.Size = s.Size; c.Written = s.Written; c.Still = now; } return; }
        Add(s, now);
    }

    public List<FileStat> Tick(DateTime now) {
        List<FileStat> done = new List<FileStat>();
        if (disposed) return done;
        Finish(now);
        if (Suspended) {
            if (job == null && now >= nextRetry) { nextRetry = now.AddSeconds(Files.RetrySeconds); Start(true, now, TimeSpan.Zero); Finish(now); }
            return done;
        }
        if (!ready) return done;
        if (errored) { errored = false; Rewatch(); rescanWanted = true; }
        string[] t; lock (gate) { t = new string[touched.Count]; touched.CopyTo(t); touched.Clear(); }
        foreach (string p in t) {
            FileStat s = null; try { s = files.Stat(p); } catch (Exception) { }
            if (s == null) { cands.Remove(p); continue; }
            Saw(s, now);
        }
        if ((rescanWanted || now >= nextRescan) && job == null) {
            rescanWanted = false; nextRescan = now.AddSeconds(Files.RescanSeconds);
            Start(false, now, TimeSpan.Zero); Finish(now);
            if (Suspended) return done;
        }
        if (now < nextCheck) return done;
        nextCheck = now.AddSeconds(Files.CheckSeconds);
        foreach (string p in new List<string>(cands.Keys)) {
            Cand c = cands[p];
            FileStat s = null; try { s = files.Stat(p); } catch (Exception) { }
            if (s == null) { cands.Remove(p); continue; }
            if (s.Size != c.Size || s.Written != c.Written) { c.Size = s.Size; c.Written = s.Written; c.Still = now; continue; }
            double still = (now - c.Still).TotalSeconds;
            if (still < Files.SettleSeconds) continue;
            bool free = s.Size > 0; if (free) { try { free = files.WriterGone(p); } catch (Exception) { free = false; } }
            if (!free) {
                // Empty, or held open, and unchanged for half an hour: a database or a log, not a delivery. It comes back if it changes.
                if (still >= GiveUpMinutes * 60) { cands.Remove(p); known[p] = new Sig(s.Size, s.Written); }
                continue;
            }
            cands.Remove(p); known[p] = new Sig(s.Size, s.Written);
            s.FirstSeen = c.FirstSeen; done.Add(s);
        }
        return done;
    }

    // What the watcher missed. A file that only moved (a folder renamed) is not new, and neither is one written before watching began.
    void Rescan(List<FileStat> all, Job j, DateTime now) {
        HashSet<string> here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileStat s in all) here.Add(s.Path);
        HashSet<string> vanished = new HashSet<string>();
        foreach (KeyValuePair<string, Sig> k in known) if (!here.Contains(k.Key)) vanished.Add(MoveKey(k.Key, k.Value.Size, k.Value.Written));
        foreach (FileStat s in all) {
            Sig k; if (known.TryGetValue(s.Path, out k) && k.Size == s.Size && k.Written == s.Written) continue;
            if (!known.ContainsKey(s.Path) && !cands.ContainsKey(s.Path) && (s.Written < armed || vanished.Contains(MoveKey(s.Path, s.Size, s.Written)))) {
                known[s.Path] = new Sig(s.Size, s.Written); continue;
            }
            Saw(s, now);
        }
        foreach (string p in new List<string>(known.Keys)) if (!here.Contains(p)) known.Remove(p);
    }
    static string MoveKey(string path, long size, DateTime written) {
        int cut = path.LastIndexOf(System.IO.Path.DirectorySeparatorChar);
        return path.Substring(cut + 1).ToLowerInvariant() + "|" + size + "|" + written.Ticks;
    }

    void Suspend(DateTime now) {
        Suspended = true; ready = false; nextRetry = now.AddSeconds(Files.RetrySeconds);
        if (watch != null) { try { watch.Dispose(); } catch (Exception) { } watch = null; }
        known.Clear(); cands.Clear(); lock (gate) touched.Clear();
    }
    public void Dispose() { disposed = true; if (watch != null) { try { watch.Dispose(); } catch (Exception) { } watch = null; } }
}
