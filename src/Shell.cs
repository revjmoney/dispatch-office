using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

public class Monitor {
    public Rectangle Bounds, Work; public float Scale = 1f; public bool Primary;
    public Monitor(Rectangle b, Rectangle work, float s, bool primary) { Bounds = b; Work = work; Scale = s; Primary = primary; }
}

// Everything that touches the real PC. Tests use a fake. Nothing here changes a watched file, a program or a Windows setting.
public interface IShell : IDisposable {
    List<Monitor> Monitors();
    Point Offset { get; }                 // tests move every window far off-screen
    bool MayActivate { get; }             // tests never take focus from the person at the PC
    bool RegisterQuit(IntPtr h);
    void UnregisterQuit(IntPtr h);
    bool OfficeHolds();
    void HoldOffice();
    void BroadcastLeave();
    int LeaveMessage { get; }
    bool Quiet();                         // the Department of Quiet Hours asks us to keep quiet (protocol v1)
    void Play(byte[] wav);
    void StopSound();
    void ShowTray(ContextMenuStrip menu, Icon icon, string tip);
    void TrayTip(string tip);
    string SettingsDir { get; }
    IFiles Files { get; }
    IProcs Procs { get; }
    bool Ask(string question, string title);
    void Tell(string text, string title);
    void Open(string path);               // the file itself, or a web page, with whatever Windows opens it with
    void Reveal(string path);             // Explorer, with the file selected
    Route EditRoute(Route start, bool named);              // null if cancelled; named = a standing route (has a name)
    ProcInfo PickProgram(ProcGoal goal);                   // null if cancelled
}
