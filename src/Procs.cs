using System;
using System.Collections.Generic;

public class ProcInfo {
    public int Pid; public DateTime Started; public string Name = "", Title = "", CommandLine = ""; public double Cpu;
    public string Label { get { return Name + " (PID " + Pid + ")"; } }
}

public class ProcSample {
    public bool Exited; public TimeSpan Cpu; public double Gpu; public bool GpuKnown;   // Cpu and Gpu cover the program and everything it started
}

// Running programs, as Dispatch sees them: read-only. Tests use a fake.
public interface IProcs {
    List<ProcInfo> List();
    ProcSample Sample(int pid, DateTime started);   // Exited when the PID is gone or now belongs to a different program
    int Cores { get; }
}

public enum ProcGoal { Closed, Quiet }

// One program: delivered when it closes, or (for Quiet) when it has been busy and then idle for a minute.
public class ProcWatch {
    public const double SampleSeconds = 5, BusyPercent = 10, QuietPercent = 3, QuietSeconds = 60;
    public readonly ProcInfo Who; public readonly ProcGoal Goal;
    public bool Busy { get; private set; }
    public bool GpuKnown { get; private set; }
    public double LastCpu { get; private set; }
    public double LastGpu { get; private set; }
    readonly IProcs procs;
    DateTime nextSample, lastAt; TimeSpan lastCpu; bool haveLast, done; DateTime? quietSince;

    public ProcWatch(IProcs p, ProcInfo who, ProcGoal goal, DateTime now) { procs = p; Who = who; Goal = goal; nextSample = now; GpuKnown = true; }

    // null while waiting; "closed" or "quiet" once.
    public string Tick(DateTime now) {
        if (done || now < nextSample) return null;
        nextSample = now.AddSeconds(SampleSeconds);
        ProcSample s; try { s = procs.Sample(Who.Pid, Who.Started); } catch (Exception) { return null; }
        if (s == null) return null;
        if (s.Exited) { done = true; return "closed"; }
        GpuKnown = s.GpuKnown; LastGpu = s.GpuKnown ? s.Gpu : 0;
        if (!haveLast) { haveLast = true; lastAt = now; lastCpu = s.Cpu; if (LastGpu > BusyPercent) Busy = true; return null; }
        double secs = (now - lastAt).TotalSeconds;
        LastCpu = secs <= 0 ? 0 : Math.Max(0, (s.Cpu - lastCpu).TotalSeconds) / secs * 100.0;   // percent of one core, so one busy thread counts on any PC
        lastAt = now; lastCpu = s.Cpu;
        if (Goal != ProcGoal.Quiet) return null;
        if (LastCpu > BusyPercent || LastGpu > BusyPercent) Busy = true;
        if (Busy && LastCpu < QuietPercent && LastGpu < QuietPercent) {
            if (quietSince == null) quietSince = now;
            else if ((now - quietSince.Value).TotalSeconds >= QuietSeconds - 0.01) { done = true; return "quiet"; }
        } else quietSince = null;
        return null;
    }
}
