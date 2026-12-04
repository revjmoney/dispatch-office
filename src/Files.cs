using System;
using System.Collections.Generic;
using System.IO;

public class FileStat {
    public string Path; public long Size; public DateTime Written;
    public DateTime FirstSeen;   // set by FolderWatch: when Dispatch first noticed it
}

// The disk, as Dispatch sees it: read-only. Tests use a fake.
public interface IFiles {
    string Canonical(string dir);                      // the folder's full, long name (never its 8.3 short name)
    bool DirExists(string dir);
    List<FileStat> List(string dir, bool subdirs);     // may throw if the folder is gone
    FileStat Stat(string path);                        // null when there is no such file
    bool WriterGone(string path);                      // true when nobody holds it open for writing
    IDisposable Watch(string dir, bool subdirs, Action<string> changed, Action overflow);   // callbacks on any thread
}

public static class Files {
    public const double SettleSeconds = 15, CheckSeconds = 1, RescanSeconds = 60, RetrySeconds = 30;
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
public class FolderWatch : IDisposable {
    class Cand { public long Size; public DateTime Written, Still, FirstSeen; }
    struct Sig { public long Size; public DateTime Written; public Sig(long s, DateTime w) { Size = s; Written = w; } }

    public readonly string Dir; public readonly bool Subdirs; public readonly List<string> Types;
    public bool Suspended { get; private set; }
    public int Waiting { get { return cands.Count; } }

    readonly IFiles files;
    readonly Dictionary<string, Sig> known = new Dictionary<string, Sig>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Cand> cands = new Dictionary<string, Cand>(StringComparer.OrdinalIgnoreCase);
    readonly List<string> touched = new List<string>();
    readonly object gate = new object();
    volatile bool overflow;
    IDisposable watch; DateTime nextCheck, nextRescan, nextRetry;

    public FolderWatch(IFiles f, string dir, bool subdirs, List<string> types, DateTime now, TimeSpan lookBack) {
        files = f; string c = dir; try { c = f.Canonical(dir) ?? dir; } catch (Exception) { }
        Dir = c.TrimEnd('/', System.IO.Path.DirectorySeparatorChar); Subdirs = subdirs; Types = types ?? new List<string>();
        if (!Begin(now, lookBack)) { Suspended = true; nextRetry = now.AddSeconds(Files.RetrySeconds); }
    }

    // Everything already there is known; with a look back, recently written files are still in the running.
    bool Begin(DateTime now, TimeSpan lookBack) {
        List<FileStat> all;
        try { if (!files.DirExists(Dir)) return false; all = files.List(Dir, Subdirs); } catch (Exception) { return false; }
        known.Clear(); cands.Clear();
        foreach (FileStat s in all) {
            if (lookBack > TimeSpan.Zero && s.Written >= now - lookBack && Counts(s.Path)) Add(s, now);
            else known[s.Path] = new Sig(s.Size, s.Written);
        }
        try { watch = files.Watch(Dir, Subdirs, Touch, Overflow); } catch (Exception) { watch = null; }
        nextCheck = now; nextRescan = now.AddSeconds(Files.RescanSeconds);
        return true;
    }

    public void Touch(string path) { if (path == null) return; lock (gate) touched.Add(path); }
    public void Overflow() { overflow = true; }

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
        if (Suspended) {
            if (now >= nextRetry) { nextRetry = now.AddSeconds(Files.RetrySeconds); if (Begin(now, TimeSpan.Zero)) Suspended = false; }
            return done;
        }
        string[] t; lock (gate) { t = touched.ToArray(); touched.Clear(); }
        foreach (string p in t) {
            FileStat s = null; try { s = files.Stat(p); } catch (Exception) { }
            if (s == null) { cands.Remove(p); continue; }
            Saw(s, now);
        }
        if (overflow || now >= nextRescan) {
            overflow = false; nextRescan = now.AddSeconds(Files.RescanSeconds);
            if (!Rescan(now)) { Suspend(now); return done; }
        }
        if (now < nextCheck) return done;
        nextCheck = now.AddSeconds(Files.CheckSeconds);
        foreach (string p in new List<string>(cands.Keys)) {
            Cand c = cands[p];
            FileStat s = null; try { s = files.Stat(p); } catch (Exception) { }
            if (s == null) { cands.Remove(p); continue; }
            if (s.Size != c.Size || s.Written != c.Written) { c.Size = s.Size; c.Written = s.Written; c.Still = now; continue; }
            if (s.Size <= 0 || (now - c.Still).TotalSeconds < Files.SettleSeconds) continue;
            bool free = false; try { free = files.WriterGone(p); } catch (Exception) { }
            if (!free) continue;
            cands.Remove(p); known[p] = new Sig(s.Size, s.Written);
            s.FirstSeen = c.FirstSeen; done.Add(s);
        }
        return done;
    }

    bool Rescan(DateTime now) {
        List<FileStat> all;
        try { if (!files.DirExists(Dir)) return false; all = files.List(Dir, Subdirs); } catch (Exception) { return files.DirExists(Dir); }
        HashSet<string> here = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (FileStat s in all) { here.Add(s.Path); Saw(s, now); }
        foreach (string p in new List<string>(known.Keys)) if (!here.Contains(p)) known.Remove(p);
        return true;
    }
    void Suspend(DateTime now) {
        Suspended = true; nextRetry = now.AddSeconds(Files.RetrySeconds);
        if (watch != null) { try { watch.Dispose(); } catch (Exception) { } watch = null; }
        known.Clear(); cands.Clear(); lock (gate) touched.Clear();
    }
    public void Dispose() { if (watch != null) { try { watch.Dispose(); } catch (Exception) { } watch = null; } }
}
