using System;
using System.IO;

// The bell is made here from arithmetic: no recordings, no downloads.
public static class Sounds {
    public const int Rate = 22050;
    static byte[] bell;

    // A front-desk doorbell (ding on E5, dong on C5), then the rubber stamp coming down on the slip. About 2.2 s.
    public static byte[] Bell() {
        if (bell != null) return bell;
        double len = 2.2; int n = (int)(len * Rate); double[] m = new double[n];
        Chime(m, 0.00, 659.25, 1.0);
        Chime(m, 0.55, 523.25, 1.0);
        Stamp(m, 1.70);
        double peak = 0; foreach (double v in m) peak = Math.Max(peak, Math.Abs(v));
        double gain = peak > 0 ? 0.7 / peak : 0;
        for (int i = 0; i < n; i++) m[i] *= gain;
        // a 5 ms fade at the very end so it never clicks
        for (int i = 0; i < 110; i++) m[n - 1 - i] *= i / 110.0;
        bell = Wav(m);
        return bell;
    }

    // A struck bar: a few inharmonic partials, each fading at its own rate.
    static void Chime(double[] m, double at, double f, double amp) {
        double[] ratio = { 1.0, 2.0, 2.76, 4.07 }, level = { 1.0, 0.45, 0.25, 0.12 }, decay = { 2.2, 3.5, 5.0, 7.0 };
        int start = (int)(at * Rate);
        for (int i = start; i < m.Length; i++) {
            double t = (i - start) / (double)Rate, v = 0;
            for (int k = 0; k < ratio.Length; k++) v += level[k] * Math.Exp(-decay[k] * t) * Math.Sin(2 * Math.PI * f * ratio[k] * t);
            double attack = Math.Min(1.0, t / 0.004);
            m[i] += amp * attack * v;
        }
    }

    // A thump (low sine dropping in pitch) and a short slap of paper noise.
    static void Stamp(double[] m, double at) {
        int start = (int)(at * Rate); Random r = new Random(9); double lp = 0;
        for (int i = start; i < m.Length; i++) {
            double t = (i - start) / (double)Rate;
            double f = 70 + 60 * Math.Exp(-t * 30);
            double thump = Math.Exp(-t * 18) * Math.Sin(2 * Math.PI * f * t);
            lp += 0.35 * ((r.NextDouble() * 2 - 1) - lp);
            double slap = Math.Exp(-t * 60) * lp * 1.6;
            m[i] += 1.1 * Math.Min(1.0, t / 0.002) * (thump + slap);
        }
    }

    static byte[] Wav(double[] mix) {
        MemoryStream s = new MemoryStream(); BinaryWriter w = new BinaryWriter(s); int n = mix.Length;
        w.Write("RIFF".ToCharArray()); w.Write(36 + n * 2); w.Write("WAVEfmt ".ToCharArray());
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data".ToCharArray()); w.Write(n * 2);
        for (int i = 0; i < n; i++) w.Write((short)Math.Round(Math.Max(-1, Math.Min(1, mix[i])) * 32000));
        w.Flush(); return s.ToArray();
    }
}
