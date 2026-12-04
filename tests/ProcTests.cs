using System;
using System.Collections.Generic;

// Pretend programs: CPU climbs at a set rate (percent of one core, like a per-core reading), GPU is a set percent.
class FakeProcs : IProcs {
    public class P { public ProcInfo Info; public bool Exited; public double CpuRate, Gpu; public TimeSpan Cpu; public DateTime Last; }
    public Dictionary<int, P> All = new Dictionary<int, P>();
    public bool GpuKnown = true; public int Samples; public Func<DateTime> Now;
    public int Cores { get { return 8; } }
    public ProcInfo Add(int pid, string name, string cmd) {
        P p = new P(); p.Info = new ProcInfo(); p.Info.Pid = pid; p.Info.Name = name; p.Info.CommandLine = cmd; p.Info.Started = Now().AddHours(-1); p.Last = Now();
        All[pid] = p; return p.Info;
    }
    public List<ProcInfo> List() { List<ProcInfo> l = new List<ProcInfo>(); foreach (P p in All.Values) if (!p.Exited) l.Add(p.Info); return l; }
    public void Set(int pid, double cpu, double gpu) { Advance(All[pid]); All[pid].CpuRate = cpu; All[pid].Gpu = gpu; }
    void Advance(P p) { DateTime n = Now(); p.Cpu += TimeSpan.FromSeconds((n - p.Last).TotalSeconds * p.CpuRate / 100.0); p.Last = n; }
    public ProcSample Sample(int pid, DateTime started) {
        Samples++; ProcSample s = new ProcSample(); P p;
        if (!All.TryGetValue(pid, out p) || p.Exited || p.Info.Started != started) { s.Exited = true; return s; }
        Advance(p); s.Cpu = p.Cpu; s.Gpu = p.Gpu; s.GpuKnown = GpuKnown; return s;
    }
}

static partial class Tests {
    static string RunProc(ProcWatch w, double secs) {
        for (double i = 0; i < secs - 1e-9; i += 0.1) { clock = clock.AddSeconds(0.1); string r = w.Tick(clock); if (r != null) return r; }
        return null;
    }

    static void ProcTests() {
        FakeProcs p = new FakeProcs(); p.Now = delegate { return clock; };
        ProcInfo node = p.Add(4120, "node.exe", "node hyperframes render");
        ProcWatch c = new ProcWatch(p, node, ProcGoal.Closed, clock);
        Ok(RunProc(c, 30) == null, "running: nothing");
        p.All[4120].Exited = true;
        Ok(RunProc(c, 5.1) == "closed", "exit is delivered");
        Ok(RunProc(c, 30) == null, "only once");

        // A new program that got the same PID is not the job.
        ProcInfo old = p.Add(5000, "python.exe", "main.py"); ProcWatch reuse = new ProcWatch(p, old, ProcGoal.Closed, clock);
        RunProc(reuse, 6); ProcInfo nu = p.Add(5000, "notepad.exe", "notepad"); nu.Started = clock;
        Ok(RunProc(reuse, 5.1) == "closed", "pid reuse is not the job");

        // Quiet: must be busy first.
        ProcInfo comfy = p.Add(7000, "python.exe", @"python D:\ComfyUI\main.py");
        p.Set(7000, 0.5, 0);
        ProcWatch q = new ProcWatch(p, comfy, ProcGoal.Quiet, clock);
        Ok(RunProc(q, 180) == null && !q.Busy, "idle from the start never fires");
        p.Set(7000, 40, 0); RunProc(q, 11); Ok(q.Busy, "busy noticed");
        p.Set(7000, 1, 1); Ok(RunProc(q, 55) == null, "55 s quiet: not yet");
        p.Set(7000, 4, 0); RunProc(q, 6); p.Set(7000, 1, 0);
        Ok(RunProc(q, 55) == null, "a blip to 4% starts the minute over");
        Ok(RunProc(q, 16) == "quiet", "60 s quiet after busy: delivered");

        // GPU busy with idle CPU counts as busy; GPU above 3% keeps it from being quiet.
        ProcInfo gpu = p.Add(7100, "python.exe", "ace-step"); p.Set(7100, 1, 80);
        ProcWatch g = new ProcWatch(p, gpu, ProcGoal.Quiet, clock);
        RunProc(g, 6); Ok(g.Busy, "GPU busy counts");
        p.Set(7100, 1, 5); Ok(RunProc(g, 120) == null, "GPU at 5% is not quiet");
        p.Set(7100, 1, 0); Ok(RunProc(g, 76) == "quiet", "then quiet");

        // No GPU counters on this PC: CPU only.
        p.GpuKnown = false; ProcInfo cpu = p.Add(7200, "ffmpeg.exe", "ffmpeg"); p.Set(7200, 50, 99);
        ProcWatch k = new ProcWatch(p, cpu, ProcGoal.Quiet, clock); RunProc(k, 11);
        p.Set(7200, 1, 99); Ok(RunProc(k, 76) == "quiet" && !k.GpuKnown, "unknown GPU: CPU alone decides");
        p.GpuKnown = true;

        // The program exits during a quiet watch: that is a delivery too.
        ProcInfo ex = p.Add(7300, "python.exe", "x"); p.Set(7300, 50, 0);
        ProcWatch e = new ProcWatch(p, ex, ProcGoal.Quiet, clock); RunProc(e, 11); p.All[7300].Exited = true;
        Ok(RunProc(e, 5.1) == "closed", "exit during a quiet watch: closed");

        // One core flat out on a many-core PC is busy (a single-threaded render step is only a few percent of the whole PC).
        ProcInfo one = p.Add(7400, "python.exe", "one thread"); p.Set(7400, 60, 0);
        ProcWatch o = new ProcWatch(p, one, ProcGoal.Quiet, clock); RunProc(o, 11); Ok(o.Busy, "60% of one core counts as busy");
        p.Set(7400, 1, 0); Ok(RunProc(o, 76) == "quiet", "and its quiet is noticed");

        int before = p.Samples; ProcWatch s5 = new ProcWatch(p, comfy, ProcGoal.Closed, clock); RunProc(s5, 20);
        Ok(p.Samples - before >= 4 && p.Samples - before <= 5, "samples every 5 s (" + (p.Samples - before) + ")");
    }
}
