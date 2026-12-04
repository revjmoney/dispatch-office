using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

public static class Fonts {
    // Sized in pixels times the monitor's scale (the program is per-monitor DPI aware; points would be scaled twice).
    public static Font Px(string face, float pt, float scale, FontStyle st) { return new Font(face, pt * 96f / 72f * scale, st, GraphicsUnit.Pixel); }
}

public static class Words {
    public static string Size(long b) {
        if (b < 1024) return b + (b == 1 ? " byte" : " bytes");
        if (b < 1024 * 1024) return (b / 1024.0).ToString(b < 10 * 1024 ? "0.0" : "0") + " KB";
        if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString(b < 10L * 1048576 ? "0.0" : "0") + " MB";
        return (b / 1073741824.0).ToString("0.0") + " GB";
    }
    public static string Took(TimeSpan t) {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalSeconds < 60) return (int)t.TotalSeconds + " s";
        if (t.TotalMinutes < 60) return (int)t.TotalMinutes + " min " + t.Seconds.ToString("00") + " s";
        return (int)t.TotalHours + " h " + t.Minutes.ToString("00") + " min";
    }
    public static string Short(string s, int n) { if (s == null) return ""; return s.Length <= n ? s : s.Substring(0, n - 3) + "..."; }
    public static string Headline(Slip s) {
        int n = s.Items.Count;
        if (s.Held) return "While the office was quiet, " + (n == 1 ? "a package arrived." : n + " packages arrived.");
        return n == 1 ? "Your package has arrived." : n + " packages have arrived.";
    }
    public static string ProgramLine(Package p) {
        return p.Program + (p.Outcome == "quiet" ? " has gone quiet" : " has closed") + " after " + Took(p.Took) + ".";
    }
    // One line for the Manifest.
    public static string Logged(Package p) {
        if (p.Path == null) return ProgramLine(p) + "  [" + string.Join(", ", p.For.ToArray()) + "]";
        return p.Path + "  (" + Size(p.Size) + ", in transit " + Took(p.Took) + ")  [" + string.Join(", ", p.For.ToArray()) + "]";
    }
}

public static class Layout {
    public static Monitor Primary(List<Monitor> ms) { foreach (Monitor m in ms) if (m.Primary) return m; return ms[0]; }
    // Top right of the primary monitor's work area, stacked downward (the bottom right belongs to No. 8 Overtime).
    public static Rectangle SlipAt(Monitor m, Size s, int above) {
        int gap = (int)(12 * m.Scale);
        return new Rectangle(m.Work.Right - s.Width - gap, m.Work.Top + gap + above, s.Width, s.Height);
    }
    public static Rectangle CenterIn(Monitor m, Size s) {
        return new Rectangle(m.Work.Left + (m.Work.Width - s.Width) / 2, m.Work.Top + (m.Work.Height - s.Height) / 3, s.Width, s.Height);
    }
}

// The delivery slip: on top, never takes the keyboard, signed by Doris.
public class SlipWindow : Form {
    public static readonly Color Paper = Color.FromArgb(250, 246, 228), Ink = Color.FromArgb(40, 38, 50), Red = Color.FromArgb(170, 30, 30);
    public readonly Slip Slip; public Action OpenClicked, RevealClicked, Signed;
    readonly float sc; readonly Button open, reveal, sign;
    readonly Font head, small, body, bold, script, button;
    static string scriptFace;
    List<string[]> lines = new List<string[]>();   // text, style
    int buttonsAt;

    public SlipWindow(Slip s, float scale) {
        Slip = s; sc = scale;
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.Manual; TopMost = true; ShowInTaskbar = false;
        BackColor = Paper; DoubleBuffered = true; Text = "Delivery Slip";
        head = Fonts.Px("Courier New", 11f, sc, FontStyle.Bold);
        small = Fonts.Px("Courier New", 8f, sc, FontStyle.Regular);
        body = Fonts.Px("Courier New", 9f, sc, FontStyle.Regular);
        bold = Fonts.Px("Courier New", 10f, sc, FontStyle.Bold);
        if (scriptFace == null) scriptFace = FontFamilyOr("Segoe Script", "Courier New");
        script = Fonts.Px(scriptFace, 11f, sc, FontStyle.Regular);
        button = Fonts.Px("Segoe UI", 8.5f, sc, FontStyle.Regular);
        open = MakeButton("Open"); reveal = MakeButton("Show in folder"); sign = MakeButton("Sign for it");
        open.Click += delegate { if (OpenClicked != null) OpenClicked(); };
        reveal.Click += delegate { if (RevealClicked != null) RevealClicked(); };
        sign.Click += delegate { if (Signed != null) Signed(); };
        Fill();
    }
    static string FontFamilyOr(string want, string fallback) {
        foreach (FontFamily f in FontFamily.Families) if (f.Name == want) return want;
        return fallback;
    }
    Button MakeButton(string t) {
        Button b = new Button(); b.Text = t; b.FlatStyle = FlatStyle.Flat; b.BackColor = Color.FromArgb(236, 230, 205); b.ForeColor = Ink;
        b.FlatAppearance.BorderColor = Ink; b.Font = button;
        b.TabStop = false; Controls.Add(b); return b;
    }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams {
        get { CreateParams p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x00000080 | 0x00000008; return p; }   // no activate, tool window, topmost
    }
    public bool NoActivate { get { return ShowWithoutActivation && (CreateParams.ExStyle & 0x08000000) != 0; } }
    const int WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
    protected override void WndProc(ref Message m) {
        if (m.Msg == WM_MOUSEACTIVATE) { m.Result = (IntPtr)MA_NOACTIVATE; return; }
        base.WndProc(ref m);
    }

    public Package Latest { get { for (int i = Slip.Items.Count - 1; i >= 0; i--) if (Slip.Items[i].Path != null) return Slip.Items[i]; return null; } }

    // (Re)build the text, for a new slip or one that just took in another package.
    public void Fill() {
        lines = new List<string[]>();
        lines.Add(new[] { Words.Headline(Slip), "bold" });
        int shown = 0; List<string> forAll = new List<string>();
        foreach (Package p in Slip.Items) {
            foreach (string f in p.For) if (!forAll.Contains(f)) forAll.Add(f);
            if (shown == 6) continue; shown++;
            if (p.Path == null) lines.Add(new[] { Words.ProgramLine(p), "body" });
            else lines.Add(new[] { Words.Short(Path.GetFileName(p.Path), 30), "item", Words.Size(p.Size) });
        }
        if (Slip.Items.Count > 6) lines.Add(new[] { "and " + (Slip.Items.Count - 6) + " more", "body" });
        Package last = Latest;
        if (last != null) {
            lines.Add(new[] { "in " + Words.Short(Path.GetDirectoryName(last.Path), 44), "small" });
            lines.Add(new[] { (Slip.Items.Count == 1 ? "In transit " + Words.Took(last.Took) + ". " : "") + "For: " + Words.Short(string.Join(", ", forAll.ToArray()), 34), "small" });
        } else if (forAll.Count > 0) lines.Add(new[] { "For: " + Words.Short(string.Join(", ", forAll.ToArray()), 40), "small" });
        if (Slip.Sample) lines.Add(new[] { "(A sample. Nothing was delivered.)", "small" });

        int w = (int)(380 * sc), y = (int)(52 * sc);
        heights = new List<int>();
        using (Bitmap bm = new Bitmap(1, 1)) using (Graphics g = Graphics.FromImage(bm)) {
            foreach (string[] l in lines) {
                // Long lines wrap; each line is at least its usual height.
                SizeF need = g.MeasureString(l[0], FontOf(l[1]), TextWidth(w, l));
                int hgt = Math.Max(LineHeight(l[1]), (int)Math.Ceiling(need.Height) + (int)(3 * sc));
                heights.Add(hgt); y += hgt;
            }
        }
        buttonsAt = y + (int)(8 * sc);
        bool file = last != null && !Slip.Sample;
        int bh = (int)(26 * sc), bx = (int)(14 * sc);
        open.Visible = file; reveal.Visible = file;
        if (file) {
            open.SetBounds(bx, buttonsAt, (int)(70 * sc), bh); bx += (int)(78 * sc);
            reveal.SetBounds(bx, buttonsAt, (int)(118 * sc), bh); bx += (int)(126 * sc);
        }
        sign.SetBounds(bx, buttonsAt, (int)(100 * sc), bh);
        ClientSize = new Size(w, buttonsAt + bh + (int)(40 * sc));
        Invalidate();
    }
    int LineHeight(string style) { return (int)((style == "bold" ? 24 : style == "small" ? 17 : 19) * sc); }
    Font FontOf(string style) { return style == "bold" ? bold : style == "small" ? small : body; }
    int TextWidth(int w, string[] l) { return w - (int)(28 * sc) - (l.Length > 2 ? (int)(80 * sc) : 0); }
    List<int> heights = new List<int>();

    protected override void OnPaint(PaintEventArgs e) {
        Graphics g = e.Graphics; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit; g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height, pad = (int)(14 * sc);
        using (Pen p = new Pen(Ink, Math.Max(1, sc))) g.DrawRectangle(p, 0, 0, w - 1, h - 1);
        using (Pen p = new Pen(Color.FromArgb(150, Ink), 1) { DashStyle = DashStyle.Dash }) g.DrawRectangle(p, (int)(4 * sc), (int)(4 * sc), w - 1 - (int)(8 * sc), h - 1 - (int)(8 * sc));
        using (SolidBrush ink = new SolidBrush(Ink)) {
            g.DrawString("DISPATCH OFFICE", head, ink, pad, (int)(10 * sc));
            string no = Slip.Sample ? "No. 0000" : "No. " + Slip.Number.ToString("0000");
            SizeF ns = g.MeasureString(no, body); g.DrawString(no, body, ink, w - pad - ns.Width, (int)(12 * sc));
            g.DrawString("Delivery Slip. Department of Dispatch.", small, ink, pad, (int)(29 * sc));
            using (Pen p = new Pen(Ink, 1)) g.DrawLine(p, pad, (int)(46 * sc), w - pad, (int)(46 * sc));
            int y = (int)(52 * sc);
            for (int i = 0; i < lines.Count; i++) {
                string[] l = lines[i]; int hgt = i < heights.Count ? heights[i] : LineHeight(l[1]);
                g.DrawString(l[0], FontOf(l[1]), ink, new RectangleF(pad, y, TextWidth(w, l), hgt));
                if (l.Length > 2) { SizeF s = g.MeasureString(l[2], body); g.DrawString(l[2], body, ink, w - pad - s.Width, y); }
                y += hgt;
            }
            int sy = buttonsAt + (int)(32 * sc);
            g.DrawString("Received at the front desk:", small, ink, pad, sy + (int)(4 * sc));
            using (SolidBrush blue = new SolidBrush(Color.FromArgb(30, 50, 120))) g.DrawString("Doris", script, blue, pad + (int)(190 * sc), sy - (int)(2 * sc));
        }
        // The stamp, a little crooked, as stamps are.
        GraphicsState st = g.Save();
        // Beside Doris's signature, clear of the text.
        g.TranslateTransform(w - (int)(70 * sc), buttonsAt + (int)(42 * sc)); g.RotateTransform(-12);
        using (Font sf = Fonts.Px("Courier New", 10f, sc, FontStyle.Bold))
        using (SolidBrush r = new SolidBrush(Color.FromArgb(150, Red)))
        using (Pen rp = new Pen(Color.FromArgb(150, Red), Math.Max(1.5f, 2 * sc))) {
            string t = Slip.Held ? "HELD" : "ARRIVED"; SizeF s = g.MeasureString(t, sf);
            g.DrawRectangle(rp, -s.Width / 2 - 4 * sc, -s.Height / 2 - 2 * sc, s.Width + 8 * sc, s.Height + 4 * sc);
            g.DrawString(t, sf, r, -s.Width / 2, -s.Height / 2);
        }
        g.Restore(st);
    }
    protected override void Dispose(bool d) {
        base.Dispose(d);
        if (d) { head.Dispose(); small.Dispose(); body.Dispose(); bold.Dispose(); script.Dispose(); button.Dispose(); }
    }
}

// The Manifest: every delivery, newest first.
public class ManifestWindow : Form {
    readonly TextBox box;
    public ManifestWindow(float sc) {
        Text = "Dispatch Office: the Manifest"; StartPosition = FormStartPosition.Manual; ShowInTaskbar = true;
        ClientSize = new Size((int)(760 * sc), (int)(420 * sc)); Icon = Pictures.TrayIcon();
        box = new TextBox(); box.Multiline = true; box.ReadOnly = true; box.ScrollBars = ScrollBars.Both; box.WordWrap = false;
        box.Font = Fonts.Px("Courier New", 9f, sc, FontStyle.Regular); box.Dock = DockStyle.Fill; box.BackColor = SlipWindow.Paper;
        Controls.Add(box);
    }
    public void Fill(Manifest m) {
        List<string> l = new List<string>(m.Lines); l.Reverse();
        box.Text = l.Count == 0 ? "No deliveries yet. Doris is reading a magazine." : string.Join("\r\n", l.ToArray());
        box.SelectionStart = 0; box.SelectionLength = 0;
    }
}

// Adding or editing a route, or a one-off folder dispatch (no name).
public class RouteForm : Form {
    readonly TextBox name, folder, types; readonly CheckBox subs; readonly bool named;
    public Route Result;
    public RouteForm(Route start, bool isRoute, float sc) {
        named = isRoute; Font = Fonts.Px("Segoe UI", 9f, sc, FontStyle.Regular);
        Text = isRoute ? "Dispatch Office: route" : "Dispatch Office: next file in a folder";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        Icon = Pictures.TrayIcon();
        int x = (int)(14 * sc), y = (int)(14 * sc), lw = (int)(110 * sc), fw = (int)(330 * sc), rh = (int)(32 * sc);
        Label intro = new Label(); intro.AutoSize = false; intro.SetBounds(x, y, lw + fw, (int)(36 * sc));
        intro.Text = isRoute ? "A standing route: every finished new file in this folder is delivered with a bell and a slip."
                             : "One delivery: the next finished file in this folder (one slip for a whole batch).";
        Controls.Add(intro); y += (int)(42 * sc);
        if (isRoute) { name = Field("Name", x, y, lw, fw); y += rh; }
        folder = Field("Folder", x, y, lw, fw - (int)(84 * sc));
        Button browse = new Button(); browse.Text = "Browse..."; browse.SetBounds(x + lw + fw - (int)(78 * sc), y - 1, (int)(78 * sc), (int)(25 * sc));
        browse.Click += delegate {
            using (FolderBrowserDialog d = new FolderBrowserDialog()) {
                d.Description = "Which folder does the package arrive in?"; d.SelectedPath = folder.Text;
                if (d.ShowDialog(this) == DialogResult.OK) { folder.Text = d.SelectedPath; if (named && name.Text.Trim().Length == 0) name.Text = Path.GetFileName(d.SelectedPath.TrimEnd('/', Path.DirectorySeparatorChar)); }
            }
        };
        Controls.Add(browse); y += rh;
        types = Field("File types", x, y, lw, fw); y += (int)(24 * sc);
        Label hint = new Label(); hint.Text = "For example: .png .mp4 .wav   (empty means every file)"; hint.ForeColor = Color.DimGray; hint.AutoSize = true; hint.Location = new Point(x + lw, y);
        Controls.Add(hint); y += (int)(26 * sc);
        subs = new CheckBox(); subs.Text = "Include subfolders"; subs.AutoSize = true; subs.Location = new Point(x + lw, y); Controls.Add(subs); y += rh + (int)(6 * sc);
        Button ok = new Button(); ok.Text = "OK"; ok.SetBounds(x + lw + fw - (int)(170 * sc), y, (int)(80 * sc), (int)(27 * sc));
        Button cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(x + lw + fw - (int)(80 * sc), y, (int)(80 * sc), (int)(27 * sc));
        ok.Click += delegate { Accept(); };
        Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
        ClientSize = new Size(x * 2 + lw + fw, y + (int)(41 * sc));
        Route r = start ?? new Route();
        if (named) name.Text = r.Name; folder.Text = r.Folder; types.Text = r.TypesText; subs.Checked = start == null || r.Subdirs;
    }
    TextBox Field(string label, int x, int y, int lw, int fw) {
        Label l = new Label(); l.Text = label; l.AutoSize = true; l.Location = new Point(x, y + 3); Controls.Add(l);
        TextBox t = new TextBox(); t.SetBounds(x + lw, y, fw, 24); Controls.Add(t); return t;
    }
    void Accept() {
        string f = folder.Text.Trim().Trim('"');
        if (f.Length == 0 || !Directory.Exists(f)) { MessageBox.Show(this, "Doris cannot find that folder. Please check the address.", "Dispatch Office"); return; }
        Route r = new Route(); r.Folder = f; r.Subdirs = subs.Checked; r.Types = Settings.ParseTypes(types.Text);
        r.Name = named ? Settings.Clean(name.Text) : ""; if (r.Name.Length == 0) r.Name = Path.GetFileName(f.TrimEnd('/', Path.DirectorySeparatorChar));
        if (r.Name.Length == 0) r.Name = f;
        Result = r; DialogResult = DialogResult.OK; Close();
    }
}

// Choosing a running program. The command line is shown because many programs share one name (python.exe).
public class ProgramPicker : Form {
    readonly ListView list; readonly TextBox filter; readonly List<ProcInfo> all;
    public ProcInfo Result;
    public ProgramPicker(List<ProcInfo> procs, ProcGoal goal, float sc) {
        all = procs; all.Sort(delegate(ProcInfo a, ProcInfo b) { int c = b.Cpu.CompareTo(a.Cpu); return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
        Font = Fonts.Px("Segoe UI", 9f, sc, FontStyle.Regular); Icon = Pictures.TrayIcon();
        Text = goal == ProcGoal.Closed ? "Dispatch Office: deliver when a program closes" : "Dispatch Office: deliver when a program goes quiet";
        StartPosition = FormStartPosition.CenterScreen; MinimizeBox = false; ClientSize = new Size((int)(860 * sc), (int)(480 * sc));
        Label l = new Label(); l.AutoSize = true; l.Location = new Point((int)(12 * sc), (int)(15 * sc));
        l.Text = goal == ProcGoal.Closed ? "Pick the program. The slip comes when it closes." : "Pick the program. The slip comes when it has worked and then sat idle (CPU and GPU) for a minute.";
        Controls.Add(l);
        filter = new TextBox(); filter.SetBounds((int)(12 * sc), (int)(40 * sc), (int)(300 * sc), 24); filter.TextChanged += delegate { Fill(); };
        Label fl = new Label(); fl.Text = "Filter (name, window or command line)"; fl.AutoSize = true; fl.ForeColor = Color.DimGray; fl.Location = new Point((int)(320 * sc), (int)(43 * sc));
        Controls.Add(filter); Controls.Add(fl);
        list = new ListView(); list.View = View.Details; list.FullRowSelect = true; list.MultiSelect = false; list.HideSelection = false;
        list.SetBounds((int)(12 * sc), (int)(72 * sc), ClientSize.Width - (int)(24 * sc), ClientSize.Height - (int)(120 * sc));
        list.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        list.Columns.Add("Program", (int)(140 * sc)); list.Columns.Add("PID", (int)(60 * sc)); list.Columns.Add("CPU %", (int)(60 * sc));
        list.Columns.Add("Started", (int)(80 * sc)); list.Columns.Add("Window", (int)(170 * sc)); list.Columns.Add("Command line", (int)(320 * sc));
        list.DoubleClick += delegate { Accept(); };
        Controls.Add(list);
        Button ok = new Button(); ok.Text = "Dispatch"; ok.SetBounds(ClientSize.Width - (int)(184 * sc), ClientSize.Height - (int)(38 * sc), (int)(84 * sc), (int)(27 * sc));
        Button cancel = new Button(); cancel.Text = "Cancel"; cancel.DialogResult = DialogResult.Cancel; cancel.SetBounds(ClientSize.Width - (int)(94 * sc), ClientSize.Height - (int)(38 * sc), (int)(84 * sc), (int)(27 * sc));
        ok.Anchor = cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ok.Click += delegate { Accept(); };
        Controls.Add(ok); Controls.Add(cancel); AcceptButton = ok; CancelButton = cancel;
        Fill();
    }
    void Fill() {
        string f = filter.Text.Trim();
        list.BeginUpdate(); list.Items.Clear();
        foreach (ProcInfo p in all) {
            if (f.Length > 0 && (p.Name + " " + p.Title + " " + p.CommandLine + " " + p.Pid).IndexOf(f, StringComparison.OrdinalIgnoreCase) < 0) continue;
            ListViewItem i = new ListViewItem(new[] { p.Name, p.Pid.ToString(), p.Cpu.ToString("0.0"), p.Started == DateTime.MinValue ? "" : p.Started.ToString("HH:mm"), p.Title, p.CommandLine });
            i.Tag = p; list.Items.Add(i);
        }
        list.EndUpdate();
        if (list.Items.Count > 0) list.Items[0].Selected = true;
    }
    void Accept() {
        if (list.SelectedItems.Count == 0) return;
        Result = (ProcInfo)list.SelectedItems[0].Tag; DialogResult = DialogResult.OK; Close();
    }
}

public static class Pictures {
    static Icon tray;
    // A parcel with string, 32x32, drawn here.
    public static Icon TrayIcon() {
        if (tray != null) return tray;
        using (Bitmap b = new Bitmap(32, 32)) {
            using (Graphics g = Graphics.FromImage(b)) {
                g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Color.Transparent);
                using (SolidBrush box = new SolidBrush(Color.FromArgb(196, 150, 92))) g.FillRectangle(box, 4, 8, 24, 20);
                using (SolidBrush lid = new SolidBrush(Color.FromArgb(222, 178, 116))) g.FillRectangle(lid, 3, 5, 26, 6);
                using (Pen edge = new Pen(Color.FromArgb(90, 60, 30), 1.5f)) { g.DrawRectangle(edge, 4, 8, 24, 20); g.DrawRectangle(edge, 3, 5, 26, 6); }
                using (Pen str = new Pen(Color.FromArgb(250, 246, 228), 2.5f)) { g.DrawLine(str, 16, 5, 16, 28); g.DrawLine(str, 4, 18, 28, 18); }
                using (SolidBrush red = new SolidBrush(Color.FromArgb(170, 30, 30))) g.FillRectangle(red, 19, 21, 7, 5);
            }
            tray = Icon.FromHandle(b.GetHicon());
        }
        return tray;
    }
}
