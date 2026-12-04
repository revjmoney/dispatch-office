using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

// A standing route: a folder whose finished new files are always delivered.
public class Route {
    public string Name = "", Folder = "";
    public bool Subdirs = true, On = true, Suspended;
    public List<string> Types = new List<string>();
    public string TypesText { get { return string.Join(" ", Types.ToArray()); } }
}

// Plain text in %LOCALAPPDATA%\DispatchOffice\settings.txt. A line that cannot be read is skipped, never a crash.
public class Settings {
    public List<Route> Routes = new List<Route>();
    public bool Mute; public int Slips;
    string dir;

    public static Settings Load(string dir) {
        Settings s = new Settings(); s.dir = dir;
        try {
            string f = Path.Combine(dir, "settings.txt");
            if (!File.Exists(f) && File.Exists(f + ".new")) f = f + ".new";   // a save that was cut off before it was put in place
            if (!File.Exists(f)) return s;
            foreach (string line in File.ReadAllLines(f, Encoding.UTF8)) {
                int eq = line.IndexOf('='); if (eq < 1) continue;
                string k = line.Substring(0, eq).Trim(), v = line.Substring(eq + 1);
                if (k == "mute") s.Mute = v.Trim() == "1";
                else if (k == "slips") { int n; if (int.TryParse(v.Trim(), out n) && n >= 0) s.Slips = n; }
                else if (k == "route") { Route r = ParseRoute(v); if (r != null) s.Routes.Add(r); }
            }
        } catch (Exception) { }
        return s;
    }
    // on|subdirs|types|name|folder (the folder is last, so nothing in it can confuse the split)
    static Route ParseRoute(string v) {
        string[] p = v.Split(new[] { '|' }, 5);
        if (p.Length < 5 || (p[0] != "0" && p[0] != "1") || (p[1] != "0" && p[1] != "1")) return null;
        string folder = p[4].Trim(); if (folder.Length == 0) return null;
        Route r = new Route(); r.On = p[0] == "1"; r.Subdirs = p[1] == "1"; r.Types = ParseTypes(p[2]); r.Name = p[3].Trim(); r.Folder = folder;
        if (r.Name.Length == 0) r.Name = Path.GetFileName(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar));
        return r;
    }
    public void Save() {
        try {
            Directory.CreateDirectory(dir);
            StringBuilder b = new StringBuilder();
            b.Append("# Dispatch Office settings. Routes: on|subfolders|file types|name|folder\r\n");
            b.Append("mute=" + (Mute ? "1" : "0") + "\r\n");
            b.Append("slips=" + Slips + "\r\n");
            foreach (Route r in Routes)
                b.Append("route=" + (r.On ? "1" : "0") + "|" + (r.Subdirs ? "1" : "0") + "|" + r.TypesText + "|" + Clean(r.Name) + "|" + r.Folder + "\r\n");
            string f = Path.Combine(dir, "settings.txt"), tmp = f + ".new";
            File.WriteAllText(tmp, b.ToString(), Encoding.UTF8);
            if (File.Exists(f)) File.Replace(tmp, f, null, true); else File.Move(tmp, f);
        } catch (Exception) { }
    }
    public static string Clean(string name) { return (name ?? "").Replace("|", "/").Replace("\r", " ").Replace("\n", " ").Trim(); }

    // ".PNG, mp4 *.wav" -> .png .mp4 .wav
    public static List<string> ParseTypes(string text) {
        List<string> l = new List<string>();
        if (string.IsNullOrEmpty(text)) return l;
        foreach (string raw in text.Split(new[] { ' ', ',', ';', '|', '\t' }, StringSplitOptions.RemoveEmptyEntries)) {
            string t = raw.Trim().TrimStart('*').ToLowerInvariant();
            if (t.Length == 0 || t == ".") continue;
            if (!t.StartsWith(".")) t = "." + t;
            if (!l.Contains(t)) l.Add(t);
        }
        return l;
    }
}

// The delivery log: the last 500 lines, oldest first.
public class Manifest {
    public const int Keep = 500;
    public List<string> Lines = new List<string>();
    string file;
    public static Manifest Load(string dir) {
        Manifest m = new Manifest(); m.file = Path.Combine(dir, "manifest.txt");
        try { if (File.Exists(m.file)) m.Lines.AddRange(File.ReadAllLines(m.file, Encoding.UTF8)); } catch (Exception) { }
        if (m.Lines.Count > Keep) m.Lines.RemoveRange(0, m.Lines.Count - Keep);
        return m;
    }
    public void Add(DateTime when, string what) {
        Lines.Add(when.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (what ?? "").Replace("\r", " ").Replace("\n", " "));
        if (Lines.Count > Keep) Lines.RemoveRange(0, Lines.Count - Keep);
        try { Directory.CreateDirectory(Path.GetDirectoryName(file)); File.WriteAllLines(file, Lines.ToArray(), Encoding.UTF8); } catch (Exception) { }
    }
    public void Clear() { Lines.Clear(); try { if (File.Exists(file)) File.Delete(file); } catch (Exception) { } }
}

// The schedule's clock: starts at the wall clock's time and then only moves forward, so daylight saving and clock fixes never stall it.
public class MonoClock {
    readonly DateTime start; readonly Func<TimeSpan> elapsed;
    public MonoClock(Func<DateTime> wall, Func<TimeSpan> sinceStart) { start = wall(); elapsed = sinceStart; }
    public DateTime Now() { return start + elapsed(); }
}
