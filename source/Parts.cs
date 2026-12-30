using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Reflection;
using System.Windows.Forms;

static class Ui
{
    public const string AppName = "Link Messenger";
    public static float S = 1f;                       // screen scale (1.25 = 125%)
    public static int P(int x) { return (int)Math.Round(x * S); }
    public static readonly Color Ink = Color.FromArgb(28, 28, 30);
    public static readonly Color Muted = Color.FromArgb(100, 104, 111);
    public static readonly Color Red = Color.FromArgb(166, 30, 34);
    public static readonly Color Side = Color.FromArgb(244, 245, 246);
    public static readonly Color Picked = Color.FromArgb(222, 225, 229);
    public static readonly Color Incoming = Color.FromArgb(232, 234, 237);
    public static readonly Color Line = Color.FromArgb(217, 220, 224);
    public static readonly Color[] Avatars = { Red, Color.FromArgb(52, 84, 122), Color.FromArgb(70, 74, 82), Color.FromArgb(110, 82, 48) };
    public static Font F(float size, bool bold) { return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular); }
    public static Button Btn(string text, bool primary)
    {
        Button b = new Button();
        b.Text = text;
        b.FlatStyle = FlatStyle.Flat;
        b.Font = F(10f, true);
        b.BackColor = primary ? Red : Color.White;
        b.ForeColor = primary ? Color.White : Ink;
        b.FlatAppearance.BorderColor = primary ? Red : Color.FromArgb(150, 154, 160);
        b.UseVisualStyleBackColor = false;
        return b;
    }
    public static GraphicsPath Round(Rectangle r, int rad)
    {
        int d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
    public static void Avatar(Graphics g, Rectangle r, string name, int who, Font f)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (SolidBrush b = new SolidBrush(Avatars[who])) g.FillEllipse(b, r);
        TextRenderer.DrawText(g, name.Substring(0, 1).ToUpper(), f, r, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

// Desktop and startup icons are ordinary Windows shortcuts, so they are easy to remove.
static class Setup
{
    static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LinkMessenger"); } }
    public static string Exe { get { return Path.Combine(Home, "LinkMessenger.exe"); } }
    static string InDesktop { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Ui.AppName + ".lnk"); } }
    static string InStartup { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Ui.AppName + ".lnk"); } }
    public static bool StartsWithWindows { get { return File.Exists(InStartup); } }

    static void CopyApp()
    {
        Directory.CreateDirectory(Home);
        string me = Application.ExecutablePath;
        if (!string.Equals(Path.GetFullPath(me), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase)) File.Copy(me, Exe, true);
    }
    static void Shortcut(string at, string args)
    {
        Type t = Type.GetTypeFromProgID("WScript.Shell");
        object shell = Activator.CreateInstance(t);
        object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { at });
        Type lt = lnk.GetType();
        lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, lnk, new object[] { Exe });
        lt.InvokeMember("Arguments", BindingFlags.SetProperty, null, lnk, new object[] { args });
        lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, lnk, new object[] { Home });
        lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
    }
    // If the desktop icon was set up earlier, make it open this newer copy.
    public static void Refresh() { try { if (File.Exists(Exe) && Updater.Of(Exe) < Updater.Mine) CopyApp(); } catch { } }
    public static bool IsMe { get { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(Exe), StringComparison.OrdinalIgnoreCase); } }
    public static void AddDesktopIcon() { CopyApp(); Shortcut(InDesktop, ""); }
    public static void SetStartup(bool on)
    {
        if (on) { CopyApp(); Shortcut(InStartup, "--quiet"); }
        else if (File.Exists(InStartup)) File.Delete(InStartup);
    }
}

class PopupForm : Form
{
    public readonly Msg M;
    readonly Action<PopupForm, string> answer;
    readonly Action<PopupForm, int> snoozed;
    readonly System.Windows.Forms.Timer sound = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer later = new System.Windows.Forms.Timer();
    readonly TextBox reply = new TextBox();
    bool done;
    public static DateTime LastTyped = DateTime.MinValue;
    public bool Busy { get { return later.Enabled || OwnedForms.Length > 0; } }
    public string Draft { get { return reply.Text; } set { reply.Text = value; reply.Select(value.Length, 0); } }
    public static bool AppExiting;

    // Do not take the keyboard away from whatever the person is typing in.
    protected override bool ShowWithoutActivation { get { return true; } }

    public PopupForm(Msg m, string[] names, int offset, Action<PopupForm, string> onAnswer, Action<PopupForm, int> onSnooze)
    {
        M = m; answer = onAnswer; snoozed = onSnooze;
        Text = "Message from " + names[m.From];
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowIcon = false; // the X closes the message without answering
        TopMost = true;
        BackColor = Color.White;
        GifRef gif = GifRef.Parse(m.Text);
        int more = gif == null ? 0 : 100;             // a GIF gets extra room
        ClientSize = new Size(Ui.P(520), Ui.P(366 + more));
        StartPosition = FormStartPosition.Manual;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        // Bottom right, just above the clock. More pop-ups step up and to the left so each one shows.
        Location = new Point(Math.Max(wa.Left, wa.Right - Width - Ui.P(12 + offset * 32)), Math.Max(wa.Top, wa.Bottom - Height - Ui.P(12 + offset * 32)));

        Font big = Ui.F(13f, true), small = Ui.F(9f, false);
        string line2 = (m.Conv == 3 ? "To everyone, " : "To you, ") + (m.Time.Date == DateTime.Today ? "" : m.Time.ToString("ddd, MMM d, ")) + m.Time.ToString("h:mm tt");
        Paint += delegate(object s, PaintEventArgs e)
        {
            Ui.Avatar(e.Graphics, new Rectangle(Ui.P(20), Ui.P(18), Ui.P(44), Ui.P(44)), names[m.From], m.From, big);
            TextRenderer.DrawText(e.Graphics, names[m.From], big, new Rectangle(Ui.P(76), Ui.P(14), Ui.P(420), Ui.P(28)), Ui.Ink,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, line2, small, new Rectangle(Ui.P(76), Ui.P(41), Ui.P(420), Ui.P(22)), Ui.Muted,
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };

        if (gif != null)
        {
            GifBox pic = new GifBox(gif);
            pic.Bounds = new Rectangle(Ui.P(20), Ui.P(76), Ui.P(480), Ui.P(120 + more));
            Controls.Add(pic);
        }
        TextBox body = new TextBox();
        body.Visible = gif == null;
        body.Bounds = new Rectangle(Ui.P(20), Ui.P(80), Ui.P(480), Ui.P(116));
        body.Multiline = true; body.ReadOnly = true; body.TabStop = false;
        body.BorderStyle = BorderStyle.None;
        body.BackColor = Color.White; body.ForeColor = Ui.Ink;
        body.Font = Ui.F(14f, false);
        body.ScrollBars = m.Text.Length > 140 || m.Text.Split('\n').Length > 4 ? ScrollBars.Vertical : ScrollBars.None;
        body.Text = m.Text;
        Controls.Add(body);

        string[] quick = { "Yes", "No", "Call me" };
        int x = 20;
        foreach (string q in quick)
        {
            string a = q;
            Button b = Ui.Btn(q, false);
            b.Bounds = new Rectangle(Ui.P(x), Ui.P(208 + more), Ui.P(98), Ui.P(42));
            b.TabStop = false;
            b.Click += delegate { Answer(a); };
            Controls.Add(b);
            x += 106;
        }
        Button five = Ui.Btn("Give me 5 minutes", false);
        five.Bounds = new Rectangle(Ui.P(x), Ui.P(208 + more), Ui.P(162), Ui.P(42));
        five.TabStop = false;
        five.Click += delegate { Snooze(); };
        Controls.Add(five);

        reply.Font = Ui.F(12f, false);
        reply.MaxLength = 1000;
        reply.Bounds = new Rectangle(Ui.P(20), Ui.P(272 + more), Ui.P(302), Ui.P(30));
        reply.AccessibleName = "Type an answer";
        reply.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Typed(); }
        };
        reply.TextChanged += delegate { LastTyped = DateTime.UtcNow; };
        Controls.Add(reply);
        Button send = Ui.Btn("Reply", true);
        send.Bounds = new Rectangle(Ui.P(402), Ui.P(268 + more), Ui.P(98), Ui.P(38));
        Button pick = Ui.Btn("GIF", false);
        pick.Bounds = new Rectangle(Ui.P(332), Ui.P(268 + more), Ui.P(60), Ui.P(38));
        pick.AccessibleName = "Answer with a GIF";
        pick.Click += delegate { string g = GifForm.Choose(this); if (g != null) Answer(g); };
        send.Click += delegate { Typed(); };
        Controls.Add(pick); Controls.Add(send);

        Label note = new Label();
        note.Bounds = new Rectangle(Ui.P(20), Ui.P(324 + more), Ui.P(480), Ui.P(24));
        note.Font = small; note.ForeColor = Ui.Muted;
        note.Text = "Answer, or click the X if this doesn't need one.";
        Controls.Add(note);

        ActiveControl = reply;                        // typing goes into the answer box, never onto a button

        sound.Interval = 60000;
        sound.Tick += delegate { Beep(); };
        later.Interval = 5 * 60000;
#if TEST
        later.Interval = 5000;
#endif
        later.Tick += delegate
        {
            later.Stop();
            snoozed(this, 1);
            Show();
            TopMost = true;
            ActiveControl = reply;
            Beep(); sound.Start();
        };
    }
    protected override void OnShown(EventArgs e) { base.OnShown(e); Beep(); sound.Start(); }
    void Beep() { try { SystemSounds.Exclamation.Play(); } catch { } }
    void Typed()
    {
        string s = reply.Text.Trim();
        if (s.Length == 0) { reply.Focus(); return; }
        Answer(s);
    }
    void Answer(string s) { if (!done) { Finish(); answer(this, s); } }
    public void Finish() { done = true; Close(); }
    void Snooze()
    {
        sound.Stop();
        snoozed(this, 2);
        Hide();
        later.Start();
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        bool system = e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing;
        if (!done && !AppExiting && !system) { done = true; answer(this, null); }   // the X
        sound.Stop(); later.Stop();
        base.OnFormClosing(e);
    }
    protected override void Dispose(bool d) { if (d) { sound.Dispose(); later.Dispose(); } base.Dispose(d); }
}

// The bubbles.
class ChatView : ScrollableControl
{
    class Item { public GifRef Gif; public Msg M; public Rectangle Bubble; public string Above, Below; public int AboveY, BelowY; }
    readonly List<Item> items = new List<Item>();
    List<Msg> msgs = new List<Msg>();
    string[] names;
    readonly Font text = Ui.F(11f, false), small = Ui.F(8.5f, false);
    const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

    readonly Dictionary<string, GifPlayer> players = new Dictionary<string, GifPlayer>();
    readonly System.Windows.Forms.Timer play = new System.Windows.Forms.Timer();
    protected override void Dispose(bool d) { if (d) { play.Dispose(); foreach (GifPlayer p in players.Values) p.Dispose(); players.Clear(); } base.Dispose(d); }
    GifPlayer Player(Item i)
    {
        GifPlayer p;
        if (players.TryGetValue(i.M.Key, out p) && !(p.Failed && (DateTime.UtcNow - p.FailedAt).TotalSeconds > 20)) return p;
        return players[i.M.Key] = new GifPlayer(i.Gif.Url, this, Invalidate);
    }
    void Tidy()                                       // let go of GIFs from the chat we just left
    {
        List<string> old = new List<string>(players.Keys);
        foreach (Item i in items) old.Remove(i.M.Key);
        foreach (string k in old) { players[k].Dispose(); players.Remove(k); }
    }

    public ChatView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
        AutoScroll = true;
        play.Interval = 30;
        play.Tick += delegate
        {
            if (!Visible) return;
            foreach (Item i in items)
            {
                GifPlayer p;
                if (i.Gif == null || !players.TryGetValue(i.M.Key, out p)) continue;
                Rectangle r = i.Bubble; r.Y += AutoScrollPosition.Y;
                if (r.IntersectsWith(ClientRectangle) && p.Step()) Invalidate(r);
            }
        };
        play.Start();
        ContextMenuStrip menu = new ContextMenuStrip();
        string picked = null;
        ToolStripItem copy = menu.Items.Add("Copy", null, delegate { try { if (picked != null) Clipboard.SetText(picked); } catch { } });
        menu.Opening += delegate
        {
            Point p = PointToClient(Cursor.Position);
            p.Offset(-AutoScrollPosition.X, -AutoScrollPosition.Y);
            picked = null;
            foreach (Item i in items) if (i.Bubble.Contains(p)) picked = i.Gif != null ? i.Gif.Url : i.M.Text;
            copy.Enabled = picked != null;
        };
        ContextMenuStrip = menu;
    }
    public void Set(List<Msg> m, string[] n, bool toEnd) { msgs = m; names = n; Build(); Tidy(); if (toEnd) ToEnd(); else Invalidate(); }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (names != null) { Build(); ToEnd(); } }
    protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    void ToEnd() { AutoScrollPosition = new Point(0, AutoScrollMinSize.Height); Invalidate(); }

    string StatusOf(Msg m)
    {
        if (m.Failed) return "Not sent";
        if (!m.Sent) return "Sending...";
        List<string> wait = new List<string>(), five = new List<string>(), ok = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            string who = i == 0 ? "you" : names[i];
            if (m.State[i] == 1) wait.Add(who);
            if (m.State[i] == 2) five.Add(who);
            if (m.State[i] == 3) ok.Add(who);
        }
        List<string> s = new List<string>();
        if (wait.Count > 0) s.Add("Waiting for " + string.Join(" and ", wait.ToArray()));
        if (five.Count > 0) s.Add(string.Join(" and ", five.ToArray()) + " asked for 5 minutes");
        if (s.Count > 0) return string.Join(". ", s.ToArray());
        return ok.Count > 0 && m.From == 0 ? "Seen" : null;
    }
    void Build()
    {
        items.Clear();
        int w = ClientSize.Width - Ui.P(4), y = Ui.P(14), max = Math.Max(Ui.P(120), (int)(w * 0.66));
        DateTime last = DateTime.MinValue;
        for (int k = Math.Max(0, msgs.Count - 400); k < msgs.Count; k++)
        {
            Msg m = msgs[k];
            Item it = new Item();
            it.M = m;
            if ((m.Time - last).TotalMinutes > 30 || m.Time.Date != last.Date)
            {
                it.Above = m.Time.Date == DateTime.Today ? "Today " + m.Time.ToString("h:mm tt") : m.Time.ToString("ddd, MMM d, h:mm tt");
                it.AboveY = y;
                y += Ui.P(28);
            }
            else if (k > 0 && msgs[k - 1].From != m.From) y += Ui.P(8);
            last = m.Time;
            it.Gif = GifRef.Parse(m.Text);
            Size sz = it.Gif != null ? it.Gif.Fit(Math.Min(max, Ui.P(240)), Ui.P(240)) : TextRenderer.MeasureText(m.Text, text, new Size(max, int.MaxValue), Wrap);
            int bw = it.Gif != null ? sz.Width : Math.Min(max, sz.Width + 2) + Ui.P(28), bh = it.Gif != null ? sz.Height : sz.Height + Ui.P(16);
            bool mine = m.From == 0;
            if (m.Conv == 3 && !mine) y += Ui.P(20);  // room for the name in the group chat
            it.Bubble = new Rectangle(mine ? w - bw - Ui.P(18) : Ui.P(18), y, bw, bh);
            y += bh + Ui.P(4);
            it.Below = StatusOf(m);
            if (it.Below != null) { it.BelowY = y - Ui.P(2); y += Ui.P(20); }
            items.Add(it);
        }
        AutoScrollMinSize = new Size(0, y + Ui.P(10));
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int dy = AutoScrollPosition.Y, w = ClientSize.Width;
        if (items.Count == 0)
            TextRenderer.DrawText(g, "No messages yet. Type one below.", text, ClientRectangle, Ui.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        foreach (Item it in items)
        {
            if (it.Bubble.Bottom + dy < -Ui.P(60) || it.Bubble.Top + dy > Height + Ui.P(60)) continue;
            bool mine = it.M.From == 0;
            if (it.Above != null)
                TextRenderer.DrawText(g, it.Above, small, new Rectangle(0, it.AboveY + dy, w, Ui.P(20)), Ui.Muted, TextFormatFlags.HorizontalCenter);
            Rectangle r = it.Bubble;
            r.Y += dy;
            if (it.M.Conv == 3 && !mine)
                TextRenderer.DrawText(g, names[it.M.From], small, new Rectangle(r.X + Ui.P(10), r.Y - Ui.P(19), Ui.P(300), Ui.P(18)), Ui.Muted, TextFormatFlags.NoPrefix);
            if (it.Gif != null) Player(it).Draw(g, r, small);
            else using (GraphicsPath p = Ui.Round(r, Ui.P(17)))
            using (SolidBrush b = new SolidBrush(mine ? Ui.Red : Ui.Incoming)) g.FillPath(b, p);
            Rectangle tr = new Rectangle(r.X + Ui.P(14), r.Y + Ui.P(8), r.Width - Ui.P(26), r.Height - Ui.P(14));
            if (it.Gif == null) TextRenderer.DrawText(g, it.M.Text, text, tr, mine ? Color.White : Ui.Ink, Wrap);
            if (it.Below != null)
            {
                bool open = it.Below != "Seen" && it.Below != "Sending...";
                Rectangle br = new Rectangle(Ui.P(22), it.BelowY + dy, w - Ui.P(44), Ui.P(20));
                TextRenderer.DrawText(g, it.Below, small, br, open ? Ui.Red : Ui.Muted, TextFormatFlags.NoPrefix | (mine ? TextFormatFlags.Right : TextFormatFlags.Left));
            }
        }
    }
}

class SideList : Control
{
    public int Selected = 1, Hover = -1;
    public readonly int[] Unread = new int[4];
    public readonly string[] Preview = { "", "", "", "" }, When = { "", "", "", "" };
    public string[] Names;
    public event Action<int> Picked;
    readonly Font name = Ui.F(11f, true), small = Ui.F(9f, false), init = Ui.F(13f, true);
    int RowH { get { return Ui.P(70); } }
    public SideList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Ui.Side;
        TabStop = true;
        AccessibleName = "Conversations";
    }
    public string Title(int c) { return c == 3 ? "Everyone" : Names[c]; }
    void Pick(int c) { if (c < 1 || c > 3) return; Selected = c; Invalidate(); if (Picked != null) Picked(c); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); Pick(e.Y / RowH + 1); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Down) Pick(Selected + 1);
        if (e.KeyCode == Keys.Up) Pick(Selected - 1);
        base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        for (int c = 1; c <= 3; c++)
        {
            int y = (c - 1) * RowH;
            if (c == Selected)
                using (GraphicsPath p = Ui.Round(new Rectangle(Ui.P(8), y + Ui.P(2), Width - Ui.P(16), RowH - Ui.P(4)), Ui.P(10)))
                using (SolidBrush b = new SolidBrush(Ui.Picked)) g.FillPath(b, p);
            Ui.Avatar(g, new Rectangle(Ui.P(18), y + Ui.P(13), Ui.P(44), Ui.P(44)), Title(c), c, init);
            int tx = Ui.P(72), right = Width - Ui.P(18);
            TextRenderer.DrawText(g, When[c], small, new Rectangle(right - Ui.P(70), y + Ui.P(13), Ui.P(70), Ui.P(20)), Ui.Muted, TextFormatFlags.Right | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Title(c), name, new Rectangle(tx, y + Ui.P(11), right - tx - Ui.P(66), Ui.P(24)), Ui.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, Preview[c], small, new Rectangle(tx, y + Ui.P(36), right - tx - Ui.P(26), Ui.P(20)), Ui.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Unread[c] > 0)
            {
                Rectangle r = new Rectangle(right - Ui.P(20), y + Ui.P(36), Ui.P(20), Ui.P(20));
                using (SolidBrush b = new SolidBrush(Ui.Red)) g.FillEllipse(b, r);
                TextRenderer.DrawText(g, Unread[c] > 9 ? "9+" : Unread[c].ToString(), small, r, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
        }
    }
}

