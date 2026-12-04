using System;
using System.Collections.Generic;

static partial class Tests {
    class DeskRun { public int NewSlips, Grown, Rings; public List<DateTime> RingTimes = new List<DateTime>(); }
    static DeskRun RunDesk(Desk d, double secs) {
        DeskRun r = new DeskRun();
        for (double i = 0; i < secs - 1e-9; i += 0.1) {
            clock = clock.AddSeconds(0.1); TickResult t = d.Tick();
            r.NewSlips += t.NewSlips.Count; r.Grown += t.Grown.Count; if (t.Ring) { r.Rings++; r.RingTimes.Add(clock); }
        }
        return r;
    }
    static Route MakeRoute(string name, string folder) { Route r = new Route(); r.Name = name; r.Folder = folder; return r; }

    static void DeskTests() {
        const string D = @"D:\ComfyUI\output";
        FakeFiles f = new FakeFiles(); f.Now = delegate { return clock; };
        FakeProcs p = new FakeProcs(); p.Now = delegate { return clock; };
        int numbers = 41;
        Desk d = new Desk(f, p, delegate { return clock; }, delegate { return ++numbers; });
        d.SetRoutes(new List<Route> { MakeRoute("ComfyUI", D) });
        Ok(d.Watchers.Count == 1 && !d.Watchers[0].OneOff, "route watched");

        // A batch of 4 images, 5 s apart: one slip, one ring.
        for (int i = 0; i < 4; i++) { f.Write(D + @"\img_" + i + ".png", 1000); RunDesk(d, 5); }
        DeskRun r = RunDesk(d, 20);
        Ok(d.Open.Count == 1 && d.Open[0].Items.Count == 4 && d.Open[0].Number == 42, "4-image batch: one slip with 4 (" + d.Open.Count + ")");
        Ok(d.Open[0].Items[0].For.Contains("ComfyUI"), "package says which route");
        // The bell rang once for it (during the batch).
        Slip first = d.Open[0];
        // 31 s after the previous arrival: a new slip.
        RunDesk(d, 15); f.Write(D + @"\late.png", 10); r = RunDesk(d, 17);
        Ok(r.NewSlips == 1 && d.Open.Count == 2, "an arrival more than 30 s later opens a new slip");
        d.Sign(first); d.Sign(d.Open[0]); Ok(d.Open.Count == 0, "signed");

        // Repeats: every 2 min, at most 5 rings from the newest slip.
        f.Write(D + @"\one.png", 10); r = RunDesk(d, 16 + 600);
        Ok(r.Rings == 5, "5 rings in all (" + r.Rings + ")");
        Ok(r.RingTimes.Count == 5 && Math.Abs((r.RingTimes[1] - r.RingTimes[0]).TotalSeconds - 120) < 0.5, "2 minutes apart");
        // A second slip resets the count.
        f.Write(D + @"\two.png", 10); r = RunDesk(d, 16 + 130);
        Ok(r.Rings == 2, "a new slip rings and starts the repeats over (" + r.Rings + ")");
        // Signing one of two keeps ringing; signing both stops it.
        d.Sign(d.Open[0]); r = RunDesk(d, 125); Ok(r.Rings == 1, "one slip left: still rings");
        d.Sign(d.Open[0]); r = RunDesk(d, 600); Ok(r.Rings == 0, "all signed: quiet");

        // A one-off on the same folder as the route: one package, both labels, one ring.
        Watcher w = d.Dispatch(D, true, new List<string>());
        Ok(d.Watchers.Count == 2 && w.OneOff, "dispatch armed");
        f.Write(D + @"\shared.png", 10); r = RunDesk(d, 17);
        Ok(d.Open.Count == 1 && d.Open[0].Items.Count == 1 && d.Open[0].Items[0].For.Count == 2 && r.Rings == 1 && r.NewSlips == 1, "route and dispatch merge by path");
        // The dispatch stays for its batch, then ends.
        f.Write(D + @"\shared2.png", 10); RunDesk(d, 17);
        Ok(d.Open[0].Items.Count == 2 && d.Watchers.Contains(w), "dispatch collects its batch");
        RunDesk(d, 32); Ok(!d.Watchers.Contains(w) && d.Watchers.Count == 1, "dispatch ends 30 s after its last arrival");
        d.Sign(d.Open[0]);

        // Took: from first seen to delivery.
        f.Write(D + @"\took.png", 10); RunDesk(d, 3); f.Write(D + @"\took.png", 20); RunDesk(d, 16);
        Ok(d.Open.Count == 1 && Math.Abs(d.Open[0].Items[0].Took.TotalSeconds - 18) < 1.5, "took measured (" + d.Open[0].Items[0].Took.TotalSeconds + ")");
        d.Sign(d.Open[0]);

        // A program dispatch: ends at once.
        ProcInfo node = p.Add(4120, "node.exe", "node render"); Watcher pw = d.Dispatch(node, ProcGoal.Closed);
        RunDesk(d, 10); p.All[4120].Exited = true; r = RunDesk(d, 6);
        Ok(r.NewSlips == 1 && d.Open[0].Items[0].Program == "node.exe (PID 4120)" && d.Open[0].Items[0].Outcome == "closed" && !d.Watchers.Contains(pw), "program closed: slip, watcher gone");
        d.Sign(d.Open[0]);
        // Cancel.
        Watcher cw = d.Dispatch(D, false, null); d.Cancel(cw); Ok(!d.Watchers.Contains(cw), "cancelled");

        // Routes changed: an unchanged route keeps its watch (a render in flight is not lost), a removed one stops.
        f.Write(D + @"\inflight.png", 10); RunDesk(d, 5);
        int watches = f.Watches;
        d.SetRoutes(new List<Route> { MakeRoute("ComfyUI renamed", D), MakeRoute("Renders", @"F:\renders") });
        Ok(f.Watches == watches + 1, "only the new route starts a watch");
        r = RunDesk(d, 12); Ok(r.NewSlips == 1 && d.Open[0].Items[0].For.Contains("ComfyUI renamed"), "in-flight file still delivered, under the new name");
        d.Sign(d.Open[0]);
        Route off = MakeRoute("Off", @"E:\x"); off.On = false;
        d.SetRoutes(new List<Route> { off }); Ok(d.Watchers.Count == 0, "removed and switched-off routes stop");
    }
}

static partial class Tests {
    static void DeskHoldTests() {
        const string D = @"D:\hold";
        FakeFiles f = new FakeFiles(); f.Now = delegate { return clock; };
        FakeProcs p = new FakeProcs(); p.Now = delegate { return clock; };
        int n = 0; Desk d = new Desk(f, p, delegate { return clock; }, delegate { return ++n; });
        d.SetRoutes(new List<Route> { MakeRoute("Hold", D) });
        f.Write(D + @"\a.png", 10); DeskRun r = RunDesk(d, 16 + 250);   // rang at arrival, at 2 and 4 minutes
        Ok(r.Rings == 3 && d.Open.Count == 1, "an unsigned slip rang 3 times");
        // Quiet: new arrivals are handed over, not opened, and the bell count is left alone.
        d.Holding = true; f.Write(D + @"\b.png", 10);
        List<Package> held = new List<Package>(); int rings = 0;
        int slipsWhileHolding = 0;
        for (int i = 0; i < 160; i++) { clock = clock.AddSeconds(0.1); TickResult t = d.Tick(); held.AddRange(t.Held); if (t.Ring) rings++; slipsWhileHolding += t.NewSlips.Count; }
        Ok(slipsWhileHolding == 0, "no slip opened while holding");
        Ok(held.Count == 1 && d.Open.Count == 1 && n == 1, "held, not opened, no number used");
        d.Holding = false; r = RunDesk(d, 600);
        Ok(r.Rings <= 2, "the older slip finishes its 5 rings, no more (" + r.Rings + " after)");
        // A sample does not give the older slip 5 more rings.
        Slip old = d.Open[0]; d.Sign(old);
        f.Write(D + @"\c.png", 10); RunDesk(d, 16 + 250); d.Sample(App.SampleItems(1));
        r = RunDesk(d, 600); Ok(r.Rings == 2, "a sample leaves the bell count alone (" + r.Rings + ")");
    }
}
