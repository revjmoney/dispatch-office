using System;
using System.Collections.Generic;
using System.IO;

static partial class Tests {
    static int passes, fails;
    static DateTime clock = new DateTime(2026, 12, 4, 9, 0, 0);
    static string root;
    static void Ok(bool b, string what) { if (b) passes++; else { fails++; Console.WriteLine("FAIL " + what); } }

    [STAThread]
    static int Main() {
        root = Path.Combine(Path.GetTempPath(), "dispatch_tests_" + System.Diagnostics.Process.GetCurrentProcess().Id);
        Directory.CreateDirectory(root);
        FolderWatch.Background = delegate(Action a) { a(); };   // tests run background jobs at once
        try {
            SettingsTests();
            SafetyTests();
            FolderTests();
            ProcTests();
            DeskTests();
            DeskHoldTests();
            SoundTests();
            AppTests();
        } catch (Exception e) { fails++; Console.WriteLine("CRASH " + e); }
        try { Directory.Delete(root, true); } catch (Exception) { }
        Console.WriteLine(passes + " passed, " + fails + " failed");
        return fails == 0 ? 0 : 1;
    }
}
