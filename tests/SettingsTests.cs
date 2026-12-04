using System;
using System.Collections.Generic;
using System.IO;

static partial class Tests {
    static void SettingsTests() {
        string d = Path.Combine(root, "set1");
        Settings s = Settings.Load(d);
        Ok(s.Routes.Count == 0 && !s.Mute && s.Slips == 0, "missing folder loads defaults");
        Route a = new Route(); a.Name = "ComfyUI output"; a.Folder = @"D:\ComfyUI\output"; a.Types = Settings.ParseTypes(".png .webp");
        Route b = new Route(); b.Name = "Renders"; b.Folder = @"F:\renders"; b.Subdirs = false; b.On = false;
        s.Routes.Add(a); s.Routes.Add(b); s.Mute = true; s.Slips = 42; s.Save();
        Settings t = Settings.Load(d);
        Ok(t.Routes.Count == 2 && t.Mute && t.Slips == 42, "round trip counts");
        Ok(t.Routes[0].Name == "ComfyUI output" && t.Routes[0].Folder == @"D:\ComfyUI\output" && t.Routes[0].Subdirs && t.Routes[0].On
            && t.Routes[0].Types.Count == 2 && t.Routes[0].Types[1] == ".webp", "route a survives");
        Ok(!t.Routes[1].Subdirs && !t.Routes[1].On && t.Routes[1].Types.Count == 0, "route b survives");
        List<string> ty = Settings.ParseTypes(".PNG, mp4 *.wav");
        Ok(ty.Count == 3 && ty[0] == ".png" && ty[1] == ".mp4" && ty[2] == ".wav", "types parsed");
        Ok(Settings.ParseTypes("").Count == 0 && Settings.ParseTypes(null).Count == 0, "no types means all");
        File.AppendAllText(Path.Combine(d, "settings.txt"), "route=garbage\r\nwho=knows\r\nslips=x\r\n");
        t = Settings.Load(d); Ok(t.Routes.Count == 2 && t.Slips == 42, "corrupt lines skipped");

        Manifest m = Manifest.Load(Path.Combine(root, "man1"));
        for (int i = 0; i < 600; i++) m.Add(clock.AddSeconds(i), "item " + i);
        Manifest m2 = Manifest.Load(Path.Combine(root, "man1"));
        Ok(m2.Lines.Count == 500 && m2.Lines[499].EndsWith("item 599") && m2.Lines[0].EndsWith("item 100"), "manifest keeps the last 500");
    }
}

static partial class Tests {
    static void SafetyTests() {
        // A save cut off between writing the new file and putting it in place: the routes are not lost.
        string d = Path.Combine(root, "set2"); Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "settings.txt.new"), "mute=1\r\nslips=7\r\nroute=1|1||Keep|D:/keep\r\n");
        Settings s = Settings.Load(d); Ok(s.Routes.Count == 1 && s.Slips == 7, "an interrupted save is recovered from settings.txt.new");
        s.Save(); Ok(File.Exists(Path.Combine(d, "settings.txt")) && !File.Exists(Path.Combine(d, "settings.txt.new")), "and saved properly");
        s.Slips = 8; s.Save(); Ok(Settings.Load(d).Slips == 8, "saving over an existing file");

        // The schedule runs on its own clock: a wall clock going back an hour (daylight saving ends) does not stop it.
        DateTime wall = new DateTime(2026, 11, 1, 1, 59, 0); TimeSpan gone = TimeSpan.Zero;
        MonoClock mc = new MonoClock(delegate { return wall; }, delegate { return gone; });
        DateTime a = mc.Now(); gone = TimeSpan.FromMinutes(2); wall = wall.AddMinutes(2).AddHours(-1);
        Ok(mc.Now() == a.AddMinutes(2), "the clock moves forward even when the wall clock falls back");

        // Folder dates are compared with the disk's own clock, not the schedule's.
        FakeFiles f = new FakeFiles(); f.Now = delegate { return clock; }; const string D = @"E:\renders";
        f.Put(D + @"\started.mp4", 100, clock.AddMinutes(-1));
        DateTime ahead = clock.AddHours(1);
        FolderWatch w = new FolderWatch(f, D, true, new List<string>(), ahead, TimeSpan.FromMinutes(2));
        List<FileStat> got = new List<FileStat>();
        for (int i = 0; i < 170; i++) { clock = clock.AddSeconds(0.1); ahead = ahead.AddSeconds(0.1); got.AddRange(w.Tick(ahead)); }
        Ok(Has(got, "started.mp4"), "look back uses the disk's clock");
        f.Put(D + @"\missed.mp4", 100, clock); foreach (Action o in f.Overflows.ToArray()) o();
        for (int i = 0; i < 170; i++) { clock = clock.AddSeconds(0.1); ahead = ahead.AddSeconds(0.1); got.AddRange(w.Tick(ahead)); }
        Ok(Has(got, "missed.mp4"), "a new file found by a rescan is new by the disk's clock");
    }
}
