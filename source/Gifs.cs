using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;

// A GIF travels as a normal message whose text is: gif|width|height|address|title
class GifRef
{
    public int W, H;
    public string Url = "", Small = "", Title = "";
    public string AsText { get { return "gif|" + W + "|" + H + "|" + Url + "|" + Title; } }
    public string Name { get { return Title == "" ? "GIF" : "GIF: " + Title; } }

    public static GifRef Parse(string text)
    {
        if (!text.StartsWith("gif|")) return null;
        string[] p = text.Split(new char[] { '|' }, 5);
        GifRef g = new GifRef();
        if (p.Length < 5 || !int.TryParse(p[1], out g.W) || !int.TryParse(p[2], out g.H)) return null;
        if (g.W < 1 || g.H < 1 || g.W > 2000 || g.H > 2000 || !Giphy.Allowed(p[3])) return null;
        g.Url = p[3]; g.Title = p[4];
        return g;
    }
    public static string Label(string text) { GifRef g = Parse(text); return g == null ? text : g.Name; }
    public Size Fit(int w, int h)
    {
        double k = Math.Min((double)w / W, (double)h / H);
        return new Size(Math.Max(1, (int)(W * k)), Math.Max(1, (int)(H * k)));
    }
}

static class Giphy
{
    const string BuiltIn = GiphyKey.Value;            // from Key.cs, which is not kept on the public page
#if TEST
    static readonly string Api = Environment.GetEnvironmentVariable("LM_TEST_SERVER") + "/v1/gifs/";
#else
    const string Api = "https://api.giphy.com/v1/gifs/";
#endif
    public static string Key
    {
        get { string k = BuiltIn != "" ? BuiltIn : Files.LoadSecret("giphy.dat"); return k; }
        set { if (value == "") Files.Delete("giphy.dat"); else Files.SaveSecret("giphy.dat", value); }
    }
    // Only ever load pictures from GIPHY itself.
    public static bool Allowed(string url)
    {
        Uri u;
        if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
#if TEST
        if (u.Host == "127.0.0.1") return true;
#endif
        return u.Scheme == "https" && u.Host.EndsWith(".giphy.com", StringComparison.OrdinalIgnoreCase);
    }
    public static List<GifRef> Find(string words)
    {
        if (words.Length > 50) words = words.Substring(0, 50);
        string q = "?api_key=" + Uri.EscapeDataString(Key) + "&limit=24&rating=pg";
        Dictionary<string, object> d = Json.Dict(Web.Call("GET", Api + (words == "" ? "trending" + q : "search" + q + "&q=" + Uri.EscapeDataString(words)), null, null));
        List<GifRef> list = new List<GifRef>();
        object v; d.TryGetValue("data", out v);
        object[] all = v as object[];
        if (all != null) foreach (object o in all)
        {
            Dictionary<string, object> x = o as Dictionary<string, object>;
            if (x == null || !x.TryGetValue("images", out v)) continue;
            Dictionary<string, object> im = v as Dictionary<string, object>;
            GifRef g = new GifRef();
            Dictionary<string, object> big = Pick(im, "fixed_width"), small = Pick(im, "fixed_width_small");
            if (big == null) big = Pick(im, "downsized");
            if (big == null) continue;
            g.Url = Json.Str(big, "url"); g.Small = small == null ? g.Url : Json.Str(small, "url");
            g.Title = Json.Str(x, "title").Replace("|", " ").Replace("\r", " ").Replace("\n", " ").Trim();
            if (g.Title.Length > 60) g.Title = g.Title.Substring(0, 60).Trim();
            if (!int.TryParse(Json.Str(big, "width"), out g.W) || !int.TryParse(Json.Str(big, "height"), out g.H)) continue;
            if (g.AsText.Length <= 1000 && GifRef.Parse(g.AsText) != null && Allowed(g.Small)) list.Add(g);
        }
        return list;
    }
    static Dictionary<string, object> Pick(Dictionary<string, object> im, string name)
    {
        object v;
        if (im == null || !im.TryGetValue(name, out v)) return null;
        Dictionary<string, object> d = v as Dictionary<string, object>;
        return Json.Str(d, "url") == "" ? null : d;
    }
}

// One moving picture. Everything except the download happens on the window's own thread.
class GifPlayer : IDisposable
{
    Image img; MemoryStream data;
    int[] delay; int frame, frames = 1;
    DateTime next;
    bool gone;
    public bool Failed;
    public DateTime FailedAt;
    public bool Ready { get { return img != null; } }

    public GifPlayer(string url, Control window, Action changed)
    {
        ThreadPool.QueueUserWorkItem(delegate
        {
            byte[] b = null;
            try { b = Download(url); } catch { }
            try { window.BeginInvoke((Action)delegate { if (gone) return; Open(b); changed(); }); } catch { }
        });
    }
    static byte[] Download(string url)
    {
        if (!Giphy.Allowed(url)) return null;
        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
        q.Timeout = q.ReadWriteTimeout = 20000; q.UserAgent = "LinkMessenger";
        using (WebResponse r = q.GetResponse())
        using (Stream s = r.GetResponseStream())
        using (MemoryStream m = new MemoryStream())
        {
            byte[] buf = new byte[16384]; int n;
            while ((n = s.Read(buf, 0, buf.Length)) > 0) { m.Write(buf, 0, n); if (m.Length > 10000000) return null; }
            return m.ToArray();
        }
    }
    void Open(byte[] b)
    {
        try
        {
            data = new MemoryStream(b);
            img = Image.FromStream(data);
            try
            {
                frames = img.GetFrameCount(System.Drawing.Imaging.FrameDimension.Time);
                byte[] v = img.GetPropertyItem(0x5100).Value;
                delay = new int[frames];
                for (int i = 0; i < frames; i++) { int d = BitConverter.ToInt32(v, i * 4) * 10; delay[i] = d <= 10 ? 100 : d; }
            }
            catch { if (delay == null) frames = 1; }
            if (frames > 1) next = DateTime.UtcNow.AddMilliseconds(delay[0]);
        }
        catch { img = null; Failed = true; FailedAt = DateTime.UtcNow; }
    }
    public bool Step()                                // true when the picture changed
    {
        if (img == null || frames < 2 || DateTime.UtcNow < next) return false;
        frame = (frame + 1) % frames;
        try { img.SelectActiveFrame(System.Drawing.Imaging.FrameDimension.Time, frame); } catch { frames = 1; return false; }
        next = DateTime.UtcNow.AddMilliseconds(delay[frame]);
        return true;
    }
    public void Draw(Graphics g, Rectangle r, Font f)
    {
        if (img != null) { g.DrawImage(img, r); return; }
        using (SolidBrush b = new SolidBrush(Ui.Incoming)) g.FillRectangle(b, r);
        TextRenderer.DrawText(g, Failed ? "GIF did not load" : "Loading...", f, r, Ui.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
    }
    public void Dispose() { gone = true; if (img != null) img.Dispose(); if (data != null) data.Dispose(); img = null; }
}

// Shows one GIF, used in the pop-up.
class GifBox : Control
{
    readonly GifPlayer p; readonly GifRef g;
    readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
    readonly Font f = Ui.F(9f, false);
    public GifBox(GifRef gif)
    {
        g = gif;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        TabStop = false; AccessibleName = g.Name;
        CreateHandle();
        p = new GifPlayer(g.Url, this, Invalidate);
        t.Interval = 30; t.Tick += delegate { if (Visible && p.Step()) Invalidate(); }; t.Start();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.White);
        Size s = g.Fit(Width, Height);
        p.Draw(e.Graphics, new Rectangle(0, (Height - s.Height) / 2, s.Width, s.Height), f);
    }
    protected override void Dispose(bool d) { if (d) { t.Dispose(); p.Dispose(); } base.Dispose(d); }
}

// The wall of GIFs to pick from.
class GifWall : ScrollableControl
{
    class Tile { public GifRef G; public Rectangle R; public GifPlayer P; }
    readonly List<Tile> tiles = new List<Tile>();
    readonly System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
    readonly Font f = Ui.F(9f, false), msgFont = Ui.F(10.5f, false);
    public int Picked = -1;
    public string Message = "";
    public event Action Chosen, Changed;
    public GifWall()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Color.White; AutoScroll = true; TabStop = true; AccessibleName = "GIFs";
        t.Interval = 30; t.Tick += delegate
        {
            foreach (Tile x in tiles) { Rectangle r = OnScreen(x); if (r.IntersectsWith(ClientRectangle) && x.P != null && x.P.Step()) Invalidate(r); }
        };
        t.Start();
    }
    Rectangle OnScreen(Tile x) { Rectangle r = x.R; r.Offset(0, AutoScrollPosition.Y); return r; }
    public GifRef Choice { get { return Picked >= 0 && Picked < tiles.Count ? tiles[Picked].G : null; } }
    public void Set(List<GifRef> list, string message)
    {
        foreach (Tile x in tiles) if (x.P != null) x.P.Dispose();
        tiles.Clear(); Picked = -1; Message = message;
        AutoScrollPosition = Point.Empty;
        const int cols = 3;
        int gap = Ui.P(8), w = (ClientSize.Width - SystemInformation.VerticalScrollBarWidth - gap * (cols + 1)) / cols;
        int[] y = { gap, gap, gap };
        foreach (GifRef g in list)
        {
            int c = 0; for (int i = 1; i < cols; i++) if (y[i] < y[c]) c = i;
            Tile x = new Tile();
            x.G = g; x.R = new Rectangle(gap + c * (w + gap), y[c], w, Math.Min(w * 2, Math.Max(Ui.P(30), w * g.H / g.W)));
            y[c] += x.R.Height + gap;
            tiles.Add(x);
        }
        AutoScrollMinSize = new Size(0, Math.Max(y[0], Math.Max(y[1], y[2])));
        Invalidate();
        if (Changed != null) Changed();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(BackColor);
        if (tiles.Count == 0) { TextRenderer.DrawText(g, Message, msgFont, ClientRectangle, Ui.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak); return; }
        for (int i = 0; i < tiles.Count; i++)
        {
            Tile x = tiles[i]; Rectangle r = OnScreen(x);
            if (!r.IntersectsWith(e.ClipRectangle)) continue;
            if (x.P == null) x.P = new GifPlayer(x.G.Small, this, Invalidate);
            x.P.Draw(g, r, f);
            if (i == Picked) using (Pen p = new Pen(Ui.Red, Ui.P(4))) { r.Inflate(-Ui.P(2), -Ui.P(2)); g.DrawRectangle(p, r); }
        }
    }
    int At(Point p) { p.Offset(0, -AutoScrollPosition.Y); for (int i = 0; i < tiles.Count; i++) if (tiles[i].R.Contains(p)) return i; return -1; }
    void Pick(int i)
    {
        Picked = i; Invalidate();
        if (i >= 0)
        {
            Rectangle r = OnScreen(tiles[i]);
            if (r.Top < 0) AutoScrollPosition = new Point(0, tiles[i].R.Top - Ui.P(8));
            else if (r.Bottom > Height) AutoScrollPosition = new Point(0, tiles[i].R.Bottom + Ui.P(8) - Height);
        }
        if (Changed != null) Changed();
    }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); int i = At(e.Location); if (i >= 0) Pick(i); }
    protected override void OnMouseDoubleClick(MouseEventArgs e) { base.OnMouseDoubleClick(e); if (At(e.Location) >= 0 && Chosen != null) Chosen(); }
    protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || base.IsInputKey(k); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (tiles.Count == 0) return;
        int d = e.KeyCode == Keys.Right ? 1 : e.KeyCode == Keys.Left ? -1 : e.KeyCode == Keys.Down ? 3 : e.KeyCode == Keys.Up ? -3 : 0;
        if (d != 0) Pick(Math.Max(0, Math.Min(tiles.Count - 1, Picked < 0 ? 0 : Picked + d)));
    }
    protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }
    protected override void Dispose(bool d) { if (d) { t.Dispose(); foreach (Tile x in tiles) if (x.P != null) x.P.Dispose(); } base.Dispose(d); }
}

class GifForm : Form
{
    readonly TextBox find = new TextBox(), key = new TextBox();
    readonly Button go = Ui.Btn("Search", false), send = Ui.Btn("Send GIF", true), save = Ui.Btn("Save", true);
    readonly GifWall wall = new GifWall();
    readonly Label by = new Label(), ask = new Label();
    int turn;
    public GifRef Result;

    // Returns the chosen GIF as message text, or null.
    public static string Choose(Form owner)
    {
        using (GifForm f = new GifForm())
        {
            f.TopMost = owner.TopMost;
            f.ShowDialog(owner);
            return f.Result == null ? null : f.Result.AsText;
        }
    }
    GifForm()
    {
        Text = "Send a GIF";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.White;
        ClientSize = new Size(Ui.P(460), Ui.P(540));
        find.Font = key.Font = Ui.F(12f, false); find.MaxLength = 50; key.MaxLength = 100;
        find.AccessibleName = "Search GIPHY"; key.AccessibleName = "GIPHY key";
        find.Bounds = new Rectangle(Ui.P(16), Ui.P(18), Ui.P(318), Ui.P(30));
        go.Bounds = new Rectangle(Ui.P(344), Ui.P(14), Ui.P(100), Ui.P(38));
        wall.Bounds = new Rectangle(Ui.P(8), Ui.P(64), Ui.P(444), Ui.P(412));
        by.Text = "Powered by GIPHY"; by.Font = Ui.F(10f, true); by.ForeColor = Ui.Ink;
        by.Bounds = new Rectangle(Ui.P(16), Ui.P(498), Ui.P(200), Ui.P(26));
        send.Bounds = new Rectangle(Ui.P(324), Ui.P(488), Ui.P(120), Ui.P(40));
        ask.Font = Ui.F(10.5f, false); ask.ForeColor = Ui.Ink;
        ask.Bounds = new Rectangle(Ui.P(30), Ui.P(150), Ui.P(400), Ui.P(74));
        key.Bounds = new Rectangle(Ui.P(30), Ui.P(236), Ui.P(290), Ui.P(30));
        save.Bounds = new Rectangle(Ui.P(330), Ui.P(232), Ui.P(100), Ui.P(38));
        Controls.AddRange(new Control[] { ask, key, save, find, go, wall, by, send });
        send.Enabled = false;
        wall.Changed += delegate { send.Enabled = wall.Choice != null; };
        wall.Chosen += delegate { Take(); };
        send.Click += delegate { Take(); };
        go.Click += delegate { Search(); };
        save.Click += delegate { SaveKey(); };
        KeyPreview = true;
        KeyDown += delegate(object o, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; Close(); }
            if (e.KeyCode != Keys.Enter || ActiveControl is Button) return;
            e.SuppressKeyPress = true;
            if (key.Visible) SaveKey(); else if (ActiveControl == wall) Take(); else Search();
        };
    }
    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Rectangle wa = Screen.FromControl(this).WorkingArea;   // keep the whole window on the screen
        Location = new Point(Math.Max(wa.Left, Math.Min(Left, wa.Right - Width)), Math.Max(wa.Top, Math.Min(Top, wa.Bottom - Height)));
        if (Giphy.Key == "") NeedKey("To turn on GIFs, paste your free GIPHY key here. You only do this once."); else { NeedKey(null); Search(); }
    }
    void NeedKey(string why)
    {
        bool need = why != null;
        ask.Text = why ?? "";
        ask.Visible = key.Visible = save.Visible = need;
        find.Visible = go.Visible = wall.Visible = send.Visible = !need;
        ActiveControl = need ? key : find;
    }
    void SaveKey()
    {
        string k = key.Text.Trim();
        if (k == "") { key.Focus(); return; }
        try { Giphy.Key = k; } catch (Exception x) { MessageBox.Show(this, "That did not work: " + x.Message, Ui.AppName); return; }
        NeedKey(null); Search();
    }
    void Search()
    {
        string words = find.Text.Trim();
        int mine = ++turn;
        wall.Set(new List<GifRef>(), "Loading...");
        ThreadPool.QueueUserWorkItem(delegate
        {
            List<GifRef> list = null; string err = ""; bool bad = false;
            try { list = Giphy.Find(words); }
            catch (ApiError x)
            {
                bad = x.Status == 401 || x.Status == 403;
                err = x.Status == 429 ? "You've used this hour's free GIF searches. Try again in a little while." : "GIPHY is not working right now. Try again.";
            }
            catch (WebException) { err = "Could not connect. Check the internet and try again."; }
            catch (Exception x) { err = "That did not work: " + x.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    if (IsDisposed || mine != turn) return;
                    if (bad) { Giphy.Key = ""; NeedKey("GIPHY did not accept that key. Copy it again from your GIPHY page and paste it here."); return; }
                    wall.Set(list ?? new List<GifRef>(), list == null ? err : "No GIFs found. Try other words.");
                });
            }
            catch { }
        });
    }
    void Take() { if (wall.Choice == null) return; Result = wall.Choice; Close(); }
}
