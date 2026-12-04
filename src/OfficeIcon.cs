using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The program's Windows 95 icon: assets\icon.ico, built into the exe both as its file icon and as the
// resource "icon.ico". Shared by every Office of Useless Software program; the art is drawn by
// tools/draw_icons.py in the catalog repo.
public static class OfficeIcon {
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr h);
    static Icon all; static bool looked;

    // Every size in the file, or null if the resource is missing. Shared: never dispose it.
    public static Icon All {
        get {
            if (!looked) {
                looked = true;
                try { using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("icon.ico")) if (s != null) all = new Icon(s); }
                catch (Exception) { all = null; }
            }
            return all;
        }
    }

    // Every window that does not set an icon of its own (title bar, taskbar, Alt+Tab) gets this one.
    public static void UseForWindows() {
        if (All == null) return;
        try {
            FieldInfo f = typeof(Form).GetField("defaultIcon", BindingFlags.NonPublic | BindingFlags.Static);
            if (f != null) f.SetValue(null, All);
        } catch (Exception) { }
    }

    // A new tray icon at the system's small icon size, pixels kept sharp (whole-pixel scaling only).
    // gray: drained of color. badge: draws a state mark on top, given the icon's size. The caller owns the result.
    public static Icon Tray(bool gray, Action<Graphics, int> badge) {
        int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
        int art = size >= 32 ? 32 : 16;
        using (Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.Clear(Color.Transparent);
                if (All != null) {
                    using (Icon one = new Icon(All, art, art)) using (Bitmap p = one.ToBitmap()) {
                        if (gray) Gray(p);
                        g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
                        int w = art * Math.Max(1, size / art), o = (size - w) / 2;
                        g.DrawImage(p, o, o, w, w);
                    }
                } else g.DrawIcon(SystemIcons.Application, new Rectangle(0, 0, size, size));
                if (badge != null) badge(g, size);
            }
            IntPtr h = b.GetHicon();
            try { using (Icon t = Icon.FromHandle(h)) return (Icon)t.Clone(); } finally { DestroyIcon(h); }
        }
    }

    // A round state mark with a black rim, in one corner.
    public static void Dot(Graphics g, int size, Color fill, bool right, bool bottom) {
        int d = size / 2 + 1, x = right ? size - d : 0, y = bottom ? size - d : 0;
        using (SolidBrush f = new SolidBrush(fill)) g.FillEllipse(f, x, y, d - 1, d - 1);
        g.DrawEllipse(Pens.Black, x, y, d - 1, d - 1);
    }

    static void Gray(Bitmap p) {
        for (int y = 0; y < p.Height; y++)
            for (int x = 0; x < p.Width; x++) {
                Color c = p.GetPixel(x, y);
                int v = (c.R * 30 + c.G * 59 + c.B * 11) / 100;
                v = 64 + v * 3 / 4;   // lighter, like a disabled Windows 95 icon
                p.SetPixel(x, y, Color.FromArgb(c.A, v, v, v));
            }
    }
}
