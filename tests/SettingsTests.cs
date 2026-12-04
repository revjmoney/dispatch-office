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
