using System;
using System.Collections.Generic;
using System.IO;

// Something waiting for a delivery: a standing route, or a one-off dispatch (a folder or a program).
public class Watcher {
    public string Label = ""; public bool OneOff; public Route Route;
    public FolderWatch Folder; public ProcWatch Proc;
    public DateTime Armed; public DateTime? LastArrival; public Slip Slip;
    public string Key;   // routes: what they watch, so an edit that leaves it alone keeps the watch
    public string Describe() {
        if (Proc != null) return Label;
        return Label + (Folder.Suspended ? " (route suspended: folder not found)" : Folder.Waiting > 0 ? " (" + Folder.Waiting + " in transit)" : "");
    }
}

public class Package {
    public string Path, Program, Outcome; public long Size; public TimeSpan Took;
    public List<string> For = new List<string>(); public bool Logged;
    internal long sigSize; internal DateTime sigWritten, at;
}

public class Slip {
    public int Number; public List<Package> Items = new List<Package>(); public DateTime Opened, Last; public bool Signed, Sample, Held;
}

public class TickResult {
    public List<Slip> NewSlips = new List<Slip>(), Grown = new List<Slip>();
    public List<Watcher> Ended = new List<Watcher>();
    public List<Package> Held = new List<Package>();   // arrived while Holding: no slip was opened for them
    public bool Ring;
}

// The office: every watcher, every open slip, and the bell's schedule. No windows here.
public class Desk {
    public const double BatchSeconds = 30, MergeSeconds = 120, RepeatSeconds = 120; public const int MaxRings = 5;
    public static readonly TimeSpan LookBack = TimeSpan.FromMinutes(2);
    public readonly List<Watcher> Watchers = new List<Watcher>();
    public readonly List<Slip> Open = new List<Slip>();
    readonly IFiles files; readonly IProcs procs; readonly Func<DateTime> now; readonly Func<int> number;
    readonly List<Package> recent = new List<Package>();
    public bool Holding;   // quiet hours: new arrivals are handed back in TickResult.Held instead of opening slips
    DateTime lastRing; int rings;

    public Desk(IFiles f, IProcs p, Func<DateTime> clock, Func<int> nextNumber) { files = f; procs = p; now = clock; number = nextNumber; }

    static string KeyOf(Route r) { return r.Folder.TrimEnd('\\', '/').ToLowerInvariant() + "|" + r.Subdirs + "|" + r.TypesText; }

    public void SetRoutes(List<Route> routes) {
        Dictionary<string, Route> want = new Dictionary<string, Route>();
        foreach (Route r in routes) if (r.On && !string.IsNullOrEmpty(r.Folder)) { string k = KeyOf(r); if (!want.ContainsKey(k)) want[k] = r; }
        foreach (Watcher w in Watchers.ToArray()) {
            if (w.OneOff) continue;
            Route r;
            if (want.TryGetValue(w.Key, out r)) { w.Route = r; w.Label = r.Name; want.Remove(w.Key); }
            else { w.Folder.Dispose(); Watchers.Remove(w); }
        }
        foreach (KeyValuePair<string, Route> k in want) {
            Watcher w = new Watcher(); w.Route = k.Value; w.Label = k.Value.Name; w.Key = k.Key; w.Armed = now();
            w.Folder = new FolderWatch(files, k.Value.Folder, k.Value.Subdirs, k.Value.Types, w.Armed, TimeSpan.Zero);
            Watchers.Add(w);
        }
    }

    public Watcher Dispatch(string folder, bool subdirs, List<string> types) {
        Watcher w = new Watcher(); w.OneOff = true; w.Armed = now();
        string name = Path.GetFileName(folder.TrimEnd('\\', '/')); if (name.Length == 0) name = folder;
        w.Label = "Next file in " + name;
        w.Folder = new FolderWatch(files, folder, subdirs, types ?? new List<string>(), w.Armed, LookBack);
        Watchers.Add(w); return w;
    }
    public Watcher Dispatch(ProcInfo who, ProcGoal goal) {
        Watcher w = new Watcher(); w.OneOff = true; w.Armed = now();
        w.Label = "When " + who.Label + (goal == ProcGoal.Closed ? " closes" : " goes quiet");
        w.Proc = new ProcWatch(procs, who, goal, w.Armed);
        Watchers.Add(w); return w;
    }
    public void Cancel(Watcher w) { if (w.Folder != null) w.Folder.Dispose(); Watchers.Remove(w); }

    public void Sign(Slip s) {
        s.Signed = true; Open.Remove(s);
        foreach (Watcher w in Watchers) if (w.Slip == s) w.Slip = null;
    }

    // Shown by hand (Ring the bell, /demo): rings like the real thing, but nothing is counted or logged.
    public Slip Sample(List<Package> items) {
        Slip s = new Slip(); s.Sample = true; s.Opened = s.Last = now(); s.Items.AddRange(items);
        Open.Add(s); return s;   // the caller rings it once; samples never repeat and leave the bell count alone
    }
    // What arrived while the office was quiet, on one slip, rung once (the caller rings it), then repeats like any slip.
    public Slip Held(List<Package> items) {
        Slip s = new Slip(); s.Held = true; s.Number = number(); s.Opened = s.Last = now(); s.Items.AddRange(items);
        Open.Add(s); rings = 1; lastRing = s.Opened; return s;
    }

    public TickResult Tick() {
        DateTime t = now(); TickResult res = new TickResult();
        recent.RemoveAll(delegate(Package p) { return (t - p.at).TotalSeconds > MergeSeconds; });
        foreach (Watcher w in Watchers.ToArray()) {
            if (w.Folder != null) {
                foreach (FileStat s in w.Folder.Tick(t)) Arrive(w, FilePackage(w, s, t), res, t);
                if (w.OneOff && w.LastArrival != null && (t - w.LastArrival.Value).TotalSeconds > BatchSeconds) End(w, res);
            } else {
                string outcome = w.Proc.Tick(t);
                if (outcome != null) {
                    Package p = new Package(); p.Program = w.Proc.Who.Label; p.Outcome = outcome; p.Took = t - w.Armed; p.at = t; p.For.Add(w.Label);
                    Arrive(w, p, res, t); End(w, res);
                }
            }
        }
        // The bell: every 2 minutes while anything is unsigned, at most 5 rings from the newest slip.
        if (res.NewSlips.Count > 0) { rings = 1; lastRing = t; res.Ring = true; }
        else if (Open.Exists(delegate(Slip s) { return !s.Sample; }) && rings < MaxRings && (t - lastRing).TotalSeconds >= RepeatSeconds) { rings++; lastRing = t; res.Ring = true; }
        return res;
    }

    Package FilePackage(Watcher w, FileStat s, DateTime t) {
        Package p = new Package(); p.Path = s.Path; p.Size = s.Size; p.Took = t - s.FirstSeen; p.at = t;
        p.sigSize = s.Size; p.sigWritten = s.Written; p.For.Add(w.Label); return p;
    }

    void Arrive(Watcher w, Package p, TickResult res, DateTime t) {
        w.LastArrival = t;
        // The same file seen by another route or dispatch: one package, with both names on it.
        if (p.Path != null)
            foreach (Package q in recent)
                if (string.Equals(q.Path, p.Path, StringComparison.OrdinalIgnoreCase) && q.sigSize == p.sigSize && q.sigWritten == p.sigWritten) {
                    if (!q.For.Contains(w.Label)) q.For.Add(w.Label);
                    Slip home = null; foreach (Slip s in Open) if (s.Items.Contains(q)) home = s;
                    if (home != null) { if (w.Slip == null || w.Slip.Signed) w.Slip = home; if (!res.Grown.Contains(home) && !res.NewSlips.Contains(home)) res.Grown.Add(home); }
                    return;
                }
        if (p.Path != null) recent.Add(p);
        Slip slip = w.Slip;
        if (slip != null && !slip.Signed && Open.Contains(slip) && (t - slip.Last).TotalSeconds <= BatchSeconds) {
            slip.Items.Add(p); slip.Last = t;
            if (!res.Grown.Contains(slip) && !res.NewSlips.Contains(slip)) res.Grown.Add(slip);
            return;
        }
        if (Holding) { res.Held.Add(p); return; }
        slip = new Slip(); slip.Number = number(); slip.Opened = slip.Last = t; slip.Items.Add(p);
        Open.Add(slip); w.Slip = slip; res.NewSlips.Add(slip);
    }

    void End(Watcher w, TickResult res) { if (w.Folder != null) w.Folder.Dispose(); Watchers.Remove(w); res.Ended.Add(w); }
}
