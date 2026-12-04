using System;

static partial class Tests {
    static double Peak(byte[] w, double from, double to) {
        int a = 44 + (int)(from * Sounds.Rate) * 2, b = Math.Min(w.Length, 44 + (int)(to * Sounds.Rate) * 2); double p = 0;
        for (int i = a; i + 1 < b; i += 2) p = Math.Max(p, Math.Abs((double)BitConverter.ToInt16(w, i)) / 32768.0);
        return p;
    }
    static void SoundTests() {
        byte[] w = Sounds.Bell();
        Ok(w.Length > 44 && w[0] == 'R' && w[1] == 'I' && w[8] == 'W' && BitConverter.ToInt32(w, 24) == Sounds.Rate && BitConverter.ToInt16(w, 34) == 16, "a real WAV");
        double secs = BitConverter.ToInt32(w, 40) / 2.0 / Sounds.Rate;
        Ok(secs >= 1.8 && secs <= 2.6, "about 2.2 s (" + secs + ")");
        Ok(Peak(w, 0, secs) < 0.8, "never too loud");
        Ok(Peak(w, 0.02, 0.4) > 0.15 && Peak(w, 0.6, 1.0) > 0.15 && Peak(w, 1.72, 1.85) > 0.15, "ding, dong and stamp all sound");
        Ok(Sounds.Bell() == w, "made once");
    }
}
