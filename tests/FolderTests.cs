using System;
using System.Collections.Generic;
using System.IO;

// A pretend disk: files by path, which ones a writer still holds open, and which folders exist.
class FakeFiles : IFiles {
    public Dictionary<string, FileStat> F = new Dictionary<string, FileStat>(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Held = new HashSet<string>(StringComparer.OrdinalIgnoreCase), Gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public List<Action<string>> Touches = new List<Action<string>>(); public List<Action> Overflows = new List<Action>();
    public int Watches, Disposed, Lists, OpenChecks, Stats;
    public Func<DateTime> Now;
    public DateTime WallNow() { return Now(); }
    public Dictionary<string, string> Aliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    public string Canonical(string d) { string l; return Aliases.TryGetValue(d.TrimEnd(Path.DirectorySeparatorChar), out l) ? l : d; }
    public bool DirExists(string d) { return !Gone.Contains(d.TrimEnd('/', '\\')); }
    public List<FileStat> List(string d, bool subdirs) {
        Lists++; List<FileStat> l = new List<FileStat>(); string p = d.TrimEnd('\\') + "\\";
        if (!DirExists(d)) throw new DirectoryNotFoundException(d);
        foreach (FileStat s in F.Values) {
            if (!s.Path.StartsWith(p, StringComparison.OrdinalIgnoreCase)) continue;
            if (!subdirs && s.Path.IndexOf('\\', p.Length) >= 0) continue;
            l.Add(Copy(s));
        }
        return l;
    }
    static FileStat Copy(FileStat s) { FileStat c = new FileStat(); c.Path = s.Path; c.Size = s.Size; c.Written = s.Written; return c; }
    public FileStat Stat(string path) { Stats++; FileStat s; return F.TryGetValue(path, out s) ? Copy(s) : null; }
    public bool WriterGone(string path) { OpenChecks++; return !Held.Contains(path); }
    class W : IDisposable { public FakeFiles O; public Action<string> T; public Action V; public void Dispose() { O.Disposed++; O.Touches.Remove(T); O.Overflows.Remove(V); } }
    public IDisposable Watch(string d, bool subdirs, Action<string> changed, Action overflow) {
        Watches++; Touches.Add(changed); Overflows.Add(overflow); W w = new W(); w.O = this; w.T = changed; w.V = overflow; return w;
    }
    // Write (or grow) a file now, and tell the watchers.
    public void Write(string path, long size) {
        FileStat s; if (!F.TryGetValue(path, out s)) { s = new FileStat(); s.Path = path; F[path] = s; }
        s.Size = size; s.Written = Now(); Tell(path);
    }
    public void Put(string path, long size, DateTime written) { FileStat s = new FileStat(); s.Path = path; s.Size = size; s.Written = written; F[path] = s; }
    public void Rename(string from, string to) { FileStat s = F[from]; F.Remove(from); s.Path = to; F[to] = s; Tell(from); Tell(to); }
    public void Delete(string path) { F.Remove(path); Tell(path); }
    public void Tell(string path) { foreach (Action<string> a in Touches.ToArray()) a(path); }
}

static partial class Tests {
    static List<FileStat> RunFolder(FolderWatch w, double secs) {
        List<FileStat> got = new List<FileStat>();
        for (double i = 0; i < secs - 1e-9; i += 0.1) { clock = clock.AddSeconds(0.1); got.AddRange(w.Tick(clock)); }
        return got;
    }

    static void MoreFolderTests(FakeFiles f, FolderWatch w, string D) {
        RunFolder(w, 330); List<FileStat> got;
        // A watcher error (not just an overflow) leaves it dead: it is made again.
        int made = f.Watches, gone = f.Disposed; foreach (Action o in f.Overflows.ToArray()) o(); RunFolder(w, 1);
        Ok(f.Watches == made + 1 && f.Disposed == gone + 1, "watcher made again after an error");
        // Renaming a folder of old renders is not a delivery, whether the rescan or nothing tells us.
        for (int i = 0; i < 5; i++) f.Put(Path.Combine(D, "old", "r" + i + ".png"), 100, clock.AddDays(-3));
        foreach (Action o in f.Overflows.ToArray()) o(); RunFolder(w, 20);
        for (int i = 0; i < 5; i++) { FileStat s = f.F[Path.Combine(D, "old", "r" + i + ".png")]; f.F.Remove(s.Path); s.Path = Path.Combine(D, "archive", "r" + i + ".png"); f.F[s.Path] = s; }
        f.Tell(Path.Combine(D, "old")); f.Tell(Path.Combine(D, "archive")); foreach (Action o in f.Overflows.ToArray()) o();
        Ok(RunFolder(w, 20).Count == 0, "renamed folder of old files: nothing delivered");
        // Today's renders, delivered, then their folder renamed: nothing new either.
        for (int i = 0; i < 3; i++) f.Write(Path.Combine(D, "today", "t" + i + ".png"), 50);
        Ok(RunFolder(w, 17).Count == 3, "today's renders delivered");
        for (int i = 0; i < 3; i++) { FileStat s = f.F[Path.Combine(D, "today", "t" + i + ".png")]; f.F.Remove(s.Path); s.Path = Path.Combine(D, "kept", "t" + i + ".png"); f.F[s.Path] = s; }
        f.Tell(Path.Combine(D, "today")); f.Tell(Path.Combine(D, "kept")); foreach (Action o in f.Overflows.ToArray()) o();
        Ok(RunFolder(w, 20).Count == 0, "renamed folder of delivered files: nothing delivered");
        // An old file found only by a rescan is not a package; an old file copied in (the watcher names it) is.
        f.Put(Path.Combine(D, "stale.png"), 10, clock.AddDays(-9)); foreach (Action o in f.Overflows.ToArray()) o();
        Ok(RunFolder(w, 20).Count == 0, "an old file found by a rescan alone is not delivered");
        f.Put(Path.Combine(D, "copied.png"), 10, clock.AddDays(-9)); f.Tell(Path.Combine(D, "copied.png"));
        Ok(Has(RunFolder(w, 17), "copied.png"), "an old file copied in is delivered");
        // A file held open forever (a database, a log) stops being "in transit" after 30 minutes, and comes back if it changes.
        string db = Path.Combine(D, "app.db");
        f.Write(db, 10); f.Held.Add(db);
        RunFolder(w, 60); Ok(w.Waiting == 1, "held file in transit");
        RunFolder(w, 31 * 60); Ok(w.Waiting == 0, "given up after 30 minutes still and held");
        f.Write(db, 20); RunFolder(w, 2); Ok(w.Waiting == 1, "a change brings it back"); f.Held.Clear(); RunFolder(w, 17);
        // Hundreds of change events for one file cost one look, not hundreds.
        string busy = Path.Combine(D, "busy.mp4");
        f.Write(busy, 1); int before = f.Stats; for (int i = 0; i < 300; i++) f.Tell(busy);
        w.Tick(clock.AddMilliseconds(1)); Ok(f.Stats - before <= 2, "change events for one file are merged (" + (f.Stats - before) + " looks)");
        RunFolder(w, 17);
        // Listing the folder happens off the window thread: a slow disk never blocks a tick.
        List<Action> jobs = new List<Action>(); Action<Action> inline = FolderWatch.Background;
        FolderWatch.Background = delegate(Action a) { jobs.Add(a); };
        int lists = f.Lists; FolderWatch bg = new FolderWatch(f, D, true, new List<string>(), clock, TimeSpan.Zero);
        got = RunFolder(bg, 3); Ok(f.Lists == lists && got.Count == 0 && !bg.Suspended, "constructing and ticking never list on the window thread");
        foreach (Action a in jobs.ToArray()) a(); jobs.Clear(); RunFolder(bg, 1);
        f.Write(Path.Combine(D, "after.png"), 10); got = RunFolder(bg, 17); Ok(Has(got, "after.png") && !Has(got, "old.png"), "baseline from the background, then deliveries");
        foreach (Action o in f.Overflows.ToArray()) o(); RunFolder(bg, 2); Ok(jobs.Count == 1, "a rescan is a background job too");
        f.Gone.Add(D); foreach (Action a in jobs.ToArray()) a(); jobs.Clear(); RunFolder(bg, 1); Ok(bg.Suspended, "a vanished folder found in the background suspends");
        f.Gone.Clear(); RunFolder(bg, 31); Ok(bg.Suspended && jobs.Count == 1, "the retry is a background job");
        foreach (Action a in jobs.ToArray()) a(); jobs.Clear(); RunFolder(bg, 1); Ok(!bg.Suspended, "resumed from the background");
        bg.Dispose(); FolderWatch.Background = inline;
    }

    static bool Has(List<FileStat> l, string end) { foreach (FileStat s in l) if (s.Path.EndsWith(end)) return true; return false; }

    static void FolderTests() {
        Ok(Files.Temporary("x.tmp") && Files.Temporary("x.mp4.part") && Files.Temporary("a.PARTIAL") && Files.Temporary("b.crdownload")
            && Files.Temporary("c.download") && Files.Temporary("~lock.png") && Files.Temporary(".hidden.png") && !Files.Temporary("ComfyUI_00042_.png"), "temporary names");
        Ok(Files.Wanted("a.PNG", Settings.ParseTypes("png mp4")) && !Files.Wanted("a.wav", Settings.ParseTypes("png")) && Files.Wanted("a.wav", new List<string>()), "wanted types");

        const string D = @"D:\ComfyUI\output";
        FakeFiles f = new FakeFiles(); f.Now = delegate { return clock; };
        f.Put(D + @"\old.png", 500, clock.AddDays(-2));
        f.Put(D + @"\recent.png", 500, clock.AddSeconds(-60));
        FolderWatch w = new FolderWatch(f, D, true, new List<string>(), clock, TimeSpan.Zero);
        Ok(f.Watches == 1 && !w.Suspended, "watching");
        Ok(RunFolder(w, 30).Count == 0, "baseline files are never packages");

        // A new file: delivered once it has sat still for 15 s.
        f.Write(D + @"\ComfyUI_00001_.png", 1000);
        Ok(RunFolder(w, 14.5).Count == 0, "not before 15 s");
        List<FileStat> got = RunFolder(w, 1.6);
        Ok(got.Count == 1 && got[0].Path == D + @"\ComfyUI_00001_.png" && got[0].Size == 1000, "delivered at 15 s");
        Ok(RunFolder(w, 70).Count == 0, "and only once (even after a rescan)");

        // Growth resets the clock.
        f.Write(D + @"\video.mp4", 100); RunFolder(w, 10);
        f.Write(D + @"\video.mp4", 5000); Ok(RunFolder(w, 10).Count == 0, "growth resets");
        Ok(RunFolder(w, 6).Count == 1, "then delivered");

        // Held open by the writer for 5 minutes: never delivered while held.
        f.Write(D + @"\slow.mp4", 9000); f.Held.Add(D + @"\slow.mp4");
        Ok(RunFolder(w, 300).Count == 0, "held open 5 min, no delivery");
        f.Held.Clear(); got = RunFolder(w, 1.2);
        Ok(got.Count == 1 && got[0].Path.EndsWith("slow.mp4"), "released: delivered at once");

        // Zero bytes and temporary names never.
        f.Write(D + @"\empty.png", 0); f.Write(D + @"\x.tmp", 50); f.Write(D + @"\~y.png", 50);
        Ok(RunFolder(w, 20).Count == 0, "empty and temporary files ignored");
        f.Write(D + @"\empty.png", 10); Ok(RunFolder(w, 16).Count == 1, "an empty file that fills up is delivered");

        // ffmpeg style: write a .part, then rename into place.
        f.Write(D + @"\render.mp4.part", 7000); RunFolder(w, 20);
        f.Rename(D + @"\render.mp4.part", D + @"\render.mp4");
        got = RunFolder(w, 16); Ok(got.Count == 1 && got[0].Path.EndsWith("render.mp4"), "rename into place delivers once");
        Ok(RunFolder(w, 30).Count == 0, "no second delivery for the rename");

        // A baseline file overwritten by a new render is a delivery.
        f.Write(D + @"\old.png", 777); Ok(RunFolder(w, 16).Count == 1, "overwrite of a baseline file delivers");
        // A file deleted while waiting simply goes.
        f.Write(D + @"\brief.png", 5); RunFolder(w, 3); f.Delete(D + @"\brief.png"); Ok(RunFolder(w, 20).Count == 0 && w.Waiting == 0, "deleted before settling: nothing");

        // Missed events: an overflow makes it look for itself.
        f.Put(D + @"\sneaky.png", 40, clock); foreach (Action o in f.Overflows.ToArray()) o();
        Ok(RunFolder(w, 17).Count == 1, "overflow rescan finds an unannounced file");
        // And the regular rescan catches one even without an overflow.
        f.Put(D + @"\quiet.png", 40, clock); Ok(RunFolder(w, 320).Count == 1, "regular rescan finds an unannounced file");

        // Types and subfolders.
        FolderWatch t = new FolderWatch(f, D, false, Settings.ParseTypes("png"), clock, TimeSpan.Zero);
        f.Write(D + @"\a.wav", 10); f.Write(D + @"\sub\b.png", 10); f.Write(D + @"\c.png", 10);
        got = RunFolder(t, 80); Ok(got.Count == 1 && got[0].Path.EndsWith("c.png"), "types filter and subfolders off");
        int disp = f.Disposed; t.Dispose(); Ok(f.Disposed == disp + 1, "dispose stops watching");

        // Look back: a one-off armed while the render was already writing.
        f.Put(D + @"\started.mp4", 100, clock.AddMinutes(-1)); f.Put(D + @"\ancient.mp4", 100, clock.AddMinutes(-3));
        FolderWatch lb = new FolderWatch(f, D, true, new List<string>(), clock, TimeSpan.FromMinutes(2));
        got = RunFolder(lb, 17); Ok(Has(got, "started.mp4") && !Has(got, "ancient.mp4"), "lookBack picks up a file written 1 min before arming, not 3");
        lb.Dispose();

        // A folder that goes away (drive unplugged) and comes back.
        const string R = @"F:\renders";
        f.Put(R + @"\a.mp4", 10, clock.AddDays(-1));
        FolderWatch r = new FolderWatch(f, R, true, new List<string>(), clock, TimeSpan.Zero);
        f.Gone.Add(R); f.F.Remove(R + @"\a.mp4"); foreach (Action o in f.Overflows.ToArray()) o();   // Windows reports the watched folder gone
        RunFolder(r, 70); Ok(r.Suspended, "route suspended when the folder goes");
        f.Gone.Clear(); f.Put(R + @"\a.mp4", 10, clock.AddDays(-1)); f.Put(R + @"\b.mp4", 10, clock.AddMinutes(-1));
        got = RunFolder(r, 35); Ok(!r.Suspended && got.Count == 0, "route resumed; files present on return are baseline");
        f.Write(R + @"\c.mp4", 10); Ok(RunFolder(r, 16).Count == 1, "and new files deliver again");
        FolderWatch m = new FolderWatch(f, @"Z:\nowhere", true, new List<string>(), clock, TimeSpan.Zero);
        f.Gone.Add(@"Z:\nowhere"); FolderWatch m2 = new FolderWatch(f, @"Z:\nowhere", true, new List<string>(), clock, TimeSpan.Zero);
        Ok(m2.Suspended && RunFolder(m2, 5).Count == 0, "a missing folder starts suspended, no crash");
        GC.KeepAlive(m);
        // A folder given by its short (8.3) name: Windows reports the files under the long one.
        f.Aliases[@"D:\COMFYU~1\output"] = D;
        FolderWatch sh = new FolderWatch(f, @"D:\COMFYU~1\output", true, new List<string>(), clock, TimeSpan.Zero);
        f.Write(D + @"\short.png", 10); got = RunFolder(sh, 16);
        Ok(Has(got, "short.png"), "short folder name still delivers"); sh.Dispose();
        MoreFolderTests(f, w, D);
        // FirstSeen is when it was first noticed.
        RunFolder(w, 70);   // w heard about the other tests' files too: let them all arrive first
        f.Write(D + @"\timed.png", 10); DateTime born = clock; got = RunFolder(w, 16);
        Ok(got.Count == 1 && Math.Abs((got[0].FirstSeen - born).TotalSeconds) < 1.1, "first seen recorded (" + got.Count + ")");
    }
}
