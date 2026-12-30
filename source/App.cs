// Link Messenger. For Artan, Klea and Valon at Link NY Realty.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Link Messenger")]
[assembly: AssemblyProduct("Link Messenger")]
[assembly: AssemblyCompany("Link NY Realty")]
[assembly: AssemblyVersion("1.3.1.0")]

// People: 0 = whoever is signed in here, 1 and 2 = the others. Conversations: 1, 2, or 3 for everyone.
class Msg
{
    public string Key = "", Text = "";
    public long Ms;
    public DateTime Time { get { return Web.Epoch.AddMilliseconds(Ms).ToLocalTime(); } }
    public int Conv, From;
    public int[] State = new int[3];                  // per person: 0 not asked, 1 waiting, 2 asked for 5 minutes, 3 answered
    public bool Sent = true, Failed;
}

class LoginForm : Form
{
    public Session Result;
    readonly Label title = new Label(), info = new Label(), error = new Label(), l1 = new Label(), l2 = new Label(), l3 = new Label();
    readonly TextBox email = new TextBox(), pass = new TextBox(), again = new TextBox();
    readonly Button go = Ui.Btn("", true);
    readonly LinkLabel a = new LinkLabel(), b = new LinkLabel();
    readonly CheckBox icon = new CheckBox(), startup = new CheckBox();
    string mode = "signin", idToken = "", refresh = "", mail = "";
    bool busy;

    public LoginForm(string message)
    {
        Text = Ui.AppName;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.White;
        title.Font = Ui.F(16f, true); title.ForeColor = Ui.Ink;
        info.Font = Ui.F(10f, false); info.ForeColor = Ui.Muted;
        error.Font = Ui.F(10f, true); error.ForeColor = Ui.Red;
        foreach (Label l in new Label[] { l1, l2, l3 }) { l.Font = Ui.F(9.5f, true); l.ForeColor = Ui.Ink; }
        l1.Text = "Work email"; l2.Text = "Password"; l3.Text = "Password again";
        foreach (TextBox t in new TextBox[] { email, pass, again }) t.Font = Ui.F(12f, false);
        pass.UseSystemPasswordChar = again.UseSystemPasswordChar = true;
        pass.MaxLength = again.MaxLength = 100;
        icon.Text = "Put an icon on my desktop"; startup.Text = "Open when Windows starts, so I never miss a pop-up";
        foreach (CheckBox c in new CheckBox[] { icon, startup }) { c.Font = Ui.F(9.5f, false); c.ForeColor = Ui.Ink; c.Checked = true; }
        foreach (LinkLabel l in new LinkLabel[] { a, b }) { l.Font = Ui.F(9.5f, false); l.LinkColor = l.ActiveLinkColor = Ui.Red; l.AutoSize = true; }
        Controls.AddRange(new Control[] { title, info, l1, email, l2, pass, l3, again, error, icon, startup, go, a, b });
        AcceptButton = go;
        go.Click += delegate { Go(); };
        a.LinkClicked += delegate { if (!busy) LinkA(); };
        b.LinkClicked += delegate { if (!busy) LinkB(); };
        Arrange();
        error.Text = message ?? "";
    }
    void Mode(string m) { mode = m; error.Text = ""; error.ForeColor = Ui.Red; pass.Text = again.Text = ""; Arrange(); }
    void Arrange()
    {
        bool verify = mode == "verify", create = mode == "create";
        title.Text = verify ? "Check your email" : create ? "Create your password" : "Sign in";
        info.Text = verify ? "We sent a link to " + mail + ". Click the link, then come back here. If you don't see it, look in spam."
            : create ? "For your first time only. Pick a new password for this app, not your email password."
            : "Link Messenger is for Artan, Klea and Valon.";
        go.Text = verify ? "I clicked the link" : create ? "Create account" : "Sign in";
        a.Text = verify ? "Send the email again" : create ? "Back to sign in" : "First time here? Create your password";
        b.Text = verify ? "Back to sign in" : "Forgot password?";
        b.Visible = !create;
        int y = 22, w = 400;
        title.Bounds = new Rectangle(Ui.P(28), Ui.P(y), Ui.P(w), Ui.P(34)); y += 40;
        info.Bounds = new Rectangle(Ui.P(30), Ui.P(y), Ui.P(w), Ui.P(verify ? 66 : 44)); y += verify ? 72 : 52;
        l1.Visible = email.Visible = l2.Visible = pass.Visible = !verify;
        l3.Visible = again.Visible = create;
        icon.Visible = startup.Visible = !verify;
        if (!verify)
        {
            Row(l1, email, ref y, w); Row(l2, pass, ref y, w);
            if (create) Row(l3, again, ref y, w);
            icon.Bounds = new Rectangle(Ui.P(30), Ui.P(y), Ui.P(w), Ui.P(26)); y += 28;
            startup.Bounds = new Rectangle(Ui.P(30), Ui.P(y), Ui.P(w), Ui.P(26)); y += 34;
        }
        error.Bounds = new Rectangle(Ui.P(30), Ui.P(y), Ui.P(w), Ui.P(44)); y += 48;
        go.Bounds = new Rectangle(Ui.P(30), Ui.P(y), Ui.P(w), Ui.P(42)); y += 56;
        a.Location = new Point(Ui.P(28), Ui.P(y)); y += 26;
        if (!create) { b.Location = new Point(Ui.P(28), Ui.P(y)); y += 26; }
        ClientSize = new Size(Ui.P(460), Ui.P(y + 14));
        ActiveControl = verify ? (Control)go : email.Text == "" ? email : pass;
    }
    static void Row(Label l, TextBox t, ref int y, int w)
    {
        l.Bounds = new Rectangle(Ui.P(30), Ui.P(y), Ui.P(w), Ui.P(22));
        t.Bounds = new Rectangle(Ui.P(30), Ui.P(y + 24), Ui.P(w), Ui.P(30));
        y += 66;
    }
    void Say(string s, bool good) { error.ForeColor = good ? Color.FromArgb(28, 110, 60) : Ui.Red; error.Text = s; }

    // Runs work away from the window so it never freezes.
    void Do(Func<string> work, Action<string> then)
    {
        busy = true; go.Enabled = false; Say("One moment...", true);
        ThreadPool.QueueUserWorkItem(delegate
        {
            string r = null, err = null;
            try { r = work(); }
            catch (ApiError e) { err = Explain(e.Message); }
            catch (System.Net.WebException) { err = "Could not connect. Check the internet and try again."; }
            catch (IOException) { err = "Could not connect. Check the internet and try again."; }
            catch (Exception x) { err = "That did not work: " + x.Message; }
            try
            {
                BeginInvoke((Action)delegate
                {
                    busy = false; go.Enabled = true;
                    if (err != null) Say(err, false); else { Say("", false); then(r); }
                });
            }
            catch { }                                 // window was closed
        });
    }
    static string Explain(string m)
    {
        if (m.StartsWith("EMAIL_EXISTS")) return "You already have an account. Go back and sign in, or use Forgot password.";
        if (m.StartsWith("INVALID_LOGIN") || m.StartsWith("INVALID_PASSWORD") || m.StartsWith("EMAIL_NOT_FOUND")) return "That email and password don't match. First time? Create your password below.";
        if (m.StartsWith("WEAK_PASSWORD") || m.StartsWith("PASSWORD_DOES")) return "Please pick a longer password.";
        if (m.StartsWith("TOO_MANY") || m.StartsWith("RESET_PASSWORD_EXCEED")) return "Too many tries. Wait a few minutes and try again.";
        if (m.StartsWith("USER_DISABLED")) return "This account was turned off.";
        if (m.StartsWith("ADMIN_ONLY") || m.StartsWith("OPERATION_NOT")) return "New accounts are turned off.";
        return "That did not work: " + m;
    }
    bool ReadMail()
    {
        mail = email.Text.Trim().ToLowerInvariant();
        if (mail != "" && mail.IndexOf('@') < 0) mail += People.Domain;
        if (People.IndexOf(mail) >= 0) { email.Text = mail; return true; }
        Say("Use your " + People.Domain + " email. Only Artan, Klea and Valon can sign in.", false);
        email.Focus();
        return false;
    }
    void Go()
    {
        if (busy) return;
        if (mode == "verify") { CheckVerified(); return; }
        if (!ReadMail()) return;
        string p = pass.Text;
        if (mode == "create")
        {
            if (p.Length < 8) { Say("Use at least 8 characters.", false); pass.Focus(); return; }
            if (p != again.Text) { Say("The two passwords are not the same.", false); again.Focus(); return; }
            Do(delegate
            {
                Take(Web.Account("signUp", "email", mail, "password", p, "returnSecureToken", true));
                SendLink();
                return "";
            }, delegate { Mode("verify"); });
            return;
        }
        if (p == "") { Say("Type your password.", false); pass.Focus(); return; }
        Do(delegate
        {
            Take(Web.Account("signInWithPassword", "email", mail, "password", p, "returnSecureToken", true));
            if (Verified()) return "yes";
            SendLink();
            return "no";
        }, delegate(string r) { if (r == "yes") Finish(); else Mode("verify"); });
    }
    void Take(Dictionary<string, object> d) { idToken = Json.Str(d, "idToken"); refresh = Json.Str(d, "refreshToken"); }
    void SendLink() { Web.Account("sendOobCode", "requestType", "VERIFY_EMAIL", "idToken", idToken); }
    bool Verified()
    {
        object[] u = Web.Account("lookup", "idToken", idToken)["users"] as object[];
        return u != null && u.Length > 0 && Json.Str(u[0] as Dictionary<string, object>, "emailVerified") == "True";
    }
    void CheckVerified()
    {
        Do(delegate
        {
            Dictionary<string, object> d = Web.Refresh(refresh);
            idToken = Json.Str(d, "id_token"); refresh = Json.Str(d, "refresh_token");
            return Verified() ? "yes" : "no";
        }, delegate(string r) { if (r == "yes") Finish(); else Say("Not confirmed yet. Click the link in the email first.", false); });
    }
    void LinkA()
    {
        if (mode == "verify") Do(delegate { SendLink(); return ""; }, delegate { Say("Sent. Check your email.", true); });
        else Mode(mode == "create" ? "signin" : "create");
    }
    void LinkB()
    {
        if (mode == "verify") { Mode("signin"); return; }
        if (!ReadMail()) return;
        Do(delegate { Web.Account("sendOobCode", "requestType", "PASSWORD_RESET", "email", mail); return ""; },
            delegate { Say("If you have an account, a reset link is on its way to your email.", true); });
    }
    void Finish()
    {
        Session s = new Session();
        s.Email = mail; s.RefreshToken = refresh;
        try { s.Save(); } catch { }
        string bad = "";
        try { if (icon.Checked) Setup.AddDesktopIcon(); Setup.SetStartup(startup.Checked); }
        catch (Exception x) { bad = x.Message; }
        if (bad != "") MessageBox.Show(this, "You are signed in, but the desktop icon could not be set up: " + bad, Ui.AppName);
        Result = s;
        Close();
    }
}

class MainForm : Form
{
    public string Back;                               // null = the app is closing; otherwise go back to sign-in with this message
    readonly Net net;
    readonly string[] names = new string[3], ids = new string[3], chats = new string[4];
    readonly List<Msg> all = new List<Msg>();
    readonly Dictionary<string, Msg> byKey = new Dictionary<string, Msg>();
    readonly HashSet<string> answered = new HashSet<string>();  // answered here, the server may not know yet
    readonly bool[] linked = new bool[4], loaded = new bool[4];
    readonly long[] seen = new long[4];
    readonly SideList side = new SideList();
    readonly ChatView chat = new ChatView();
    readonly TextBox box = new TextBox();
    readonly Panel head = new Panel(), foot = new Panel(), left = new Panel();
    readonly Button send = Ui.Btn("Send", true), gif = Ui.Btn("GIF", false), more = Ui.Btn("Settings", false);
    readonly Label hint = new Label();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly Font big = Ui.F(13f, true), init = Ui.F(11f, true);
    readonly List<PopupForm> pops = new List<PopupForm>();
    readonly System.Windows.Forms.Timer askTimer = new System.Windows.Forms.Timer();
    bool exiting, toldTray, updateReady, checking;
    DateTime lastCheck = DateTime.MinValue;
    string notice = "";
    int shownConv, shownCount;

    public bool Behind;
    protected override bool ShowWithoutActivation { get { return Behind; } }

    public MainForm(Session s)
    {
        PopupForm.AppExiting = false;
        int me = People.IndexOf(s.Email), n = 1;
        ids[0] = People.Ids[me]; names[0] = People.Names[me];
        for (int i = 0; i < 3; i++) if (i != me) { ids[n] = People.Ids[i]; names[n] = People.Names[i]; n++; }
        for (int c = 1; c <= 2; c++) chats[c] = string.CompareOrdinal(ids[0], ids[c]) < 0 ? ids[0] + "-" + ids[c] : ids[c] + "-" + ids[0];
        chats[3] = "all";
        LoadSeen();

        Text = Ui.AppName;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        if (Icon == null) Icon = SystemIcons.Application;
        BackColor = Color.White;
        ClientSize = new Size(Ui.P(900), Ui.P(620));
        MinimumSize = new Size(Ui.P(700), Ui.P(460));
        StartPosition = FormStartPosition.CenterScreen;

        left.Dock = DockStyle.Left; left.Width = Ui.P(270); left.BackColor = Ui.Side;
        left.Paint += delegate(object o, PaintEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, "Messages", big, new Point(Ui.P(16), Ui.P(17)), Ui.Ink);
            using (Pen p = new Pen(Ui.Line)) e.Graphics.DrawLine(p, left.Width - 1, 0, left.Width - 1, left.Height);
        };
        side.Bounds = new Rectangle(0, Ui.P(62), left.Width - 1, Ui.P(214));
        side.Names = names;
        side.Picked += delegate(int c) { Open(c); };
        left.Controls.Add(side);
        more.Bounds = new Rectangle(Ui.P(16), left.Height - Ui.P(50), Ui.P(110), Ui.P(34));
        more.Anchor = AnchorStyles.Left | AnchorStyles.Bottom;
        more.Click += delegate { SettingsMenu(); };
        left.Controls.Add(more);

        head.Dock = DockStyle.Top; head.Height = Ui.P(62); head.BackColor = Color.White;
        head.Paint += delegate(object o, PaintEventArgs e)
        {
            Ui.Avatar(e.Graphics, new Rectangle(Ui.P(18), Ui.P(13), Ui.P(36), Ui.P(36)), side.Title(side.Selected), side.Selected, init);
            TextRenderer.DrawText(e.Graphics, side.Title(side.Selected), big, new Point(Ui.P(62), Ui.P(17)), Ui.Ink, TextFormatFlags.NoPrefix);
            using (Pen p = new Pen(Ui.Line)) e.Graphics.DrawLine(p, 0, head.Height - 1, head.Width, head.Height - 1);
        };

        foot.Dock = DockStyle.Bottom; foot.Height = Ui.P(98); foot.BackColor = Color.White;
        foot.Resize += delegate { LayoutFoot(); };
        foot.Paint += delegate(object o, PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath p = Ui.Round(new Rectangle(Ui.P(16), Ui.P(8), foot.Width - Ui.P(202), Ui.P(52)), Ui.P(18)))
            using (Pen pen = new Pen(Color.FromArgb(150, 154, 160))) e.Graphics.DrawPath(pen, p);
        };
        box.Multiline = true; box.BorderStyle = BorderStyle.None; box.Font = Ui.F(11f, false); box.MaxLength = 1000;
        box.AccessibleName = "Type a message";
        box.KeyDown += delegate(object o, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; SendNow(); }
        };
        box.TextChanged += delegate { PopupForm.LastTyped = DateTime.UtcNow; };
        send.Click += delegate { SendNow(); };
        hint.Font = Ui.F(8.5f, false); hint.ForeColor = Ui.Muted;
        gif.AccessibleName = "Send a GIF";
        gif.Click += delegate { int c = side.Selected; string g = GifForm.Choose(this); if (g != null && !exiting) SendText(c, g); box.Focus(); };
        foot.Controls.Add(box); foot.Controls.Add(gif); foot.Controls.Add(send); foot.Controls.Add(hint);

        chat.Dock = DockStyle.Fill;
        Controls.Add(chat); Controls.Add(foot); Controls.Add(head); Controls.Add(left);

        ContextMenuStrip m = new ContextMenuStrip();
        m.Items.Add("Open", null, delegate { Restore(); });
        m.Items.Add("Exit", null, delegate { ExitApp(); });
        tray.Icon = Icon; tray.Text = Ui.AppName; tray.ContextMenuStrip = m;
        tray.DoubleClick += delegate { Restore(); };
        tray.BalloonTipClicked += delegate { Restore(); };
        tray.Visible = true;
        ActiveControl = box;
        LayoutFoot();

        askTimer.Interval = 200;
        askTimer.Tick += delegate { if (Program.Asked()) Restore(); Updates(); };
        askTimer.Start();

        net = new Net(s);
        foreach (Op o in net.Waiting)                 // typed earlier but not sent before the app closed
        {
            foreach (string k in o.Answers) answered.Add(k);
            if (o.Text == "" && o.State == 3) answered.Add(o.Key);
            if (o.Text != "") AddLocal(Array.IndexOf(chats, o.Chat), o);
        }
        net.Data = delegate(string c, string path, object v, bool whole) { Ui2(delegate { Took(Array.IndexOf(chats, c), path, v, whole); }); };
        net.Link = delegate(string c, bool on) { Ui2(delegate { linked[Array.IndexOf(chats, c)] = on; Hint(); }); };
        net.Refused = delegate(Op o, string why) { Ui2(delegate { Refused(o, why); }); };
        net.SignedOut = delegate(string why)
        {
            Ui2(delegate { GoToLogin(why == "NO_ACCESS" ? "This account can't open the chats. Sign in again." : "Please sign in again."); });
        };
        IntPtr h = Handle;                            // must exist before anything arrives, even when the window stays hidden
        Open(LoadDrafts());
        net.Start(new string[] { chats[1], chats[2], chats[3] });
        Setup.Refresh();
        string news = Updater.TakeNotes();
        if (news != "") tray.ShowBalloonTip(6000, "Link Messenger was updated", news, ToolTipIcon.Info);
    }

    // ---- Updates: looked for every minute, put in place when nobody is in the middle of something ----
    void Updates()
    {
        if (updateReady)
        {
            if ((DateTime.UtcNow - PopupForm.LastTyped).TotalSeconds < 20 || OwnedForms.Length > 0 || !Enabled) return;
            foreach (PopupForm p in pops) if (p.Busy) return;
            updateReady = false;                      // if it does not work, try again at the next check
            string how = !Visible ? " --quiet" : WindowState == FormWindowState.Minimized ? " --small" : Looking ? "" : " --behind";
            SaveDrafts();
            try { Updater.Swap(how); } catch { Files.Delete("draft.dat"); return; }
            Shut();
            return;
        }
#if TEST
        if ((DateTime.UtcNow - lastCheck).TotalSeconds > 5) Check(false);
#else
        if ((DateTime.UtcNow - lastCheck).TotalSeconds > 60) Check(false);
#endif
    }
    // Anything half typed is still there after the update.
    void SaveDrafts()
    {
        try
        {
            Dictionary<string, object> d = new Dictionary<string, object>(), p = new Dictionary<string, object>();
            foreach (PopupForm f in pops) if (f.M.Key != "" && f.Draft != "") p[f.M.Key] = f.Draft;
            d["who"] = ids[0]; d["chat"] = side.Selected; d["text"] = box.Text; d["pops"] = p;
            Files.SaveSecret("draft.dat", Json.To(d));
        }
        catch { }
    }
    readonly Dictionary<string, string> drafts = new Dictionary<string, string>();
    int LoadDrafts()
    {
        int c = 1;
        string t = Files.LoadSecret("draft.dat");
        if (t == "") return c;
        Files.Delete("draft.dat");
        try
        {
            Dictionary<string, object> d = Json.Dict(t);
            if (Json.Str(d, "who") != ids[0]) return c;
            foreach (KeyValuePair<string, object> k in (Dictionary<string, object>)d["pops"]) drafts[k.Key] = (string)k.Value;
            box.Text = Json.Str(d, "text"); box.SelectionStart = box.Text.Length;
            c = Math.Max(1, Math.Min(3, int.Parse(Json.Str(d, "chat"))));
        }
        catch { }
        return c;
    }
    void Check(bool say)
    {
        if (checking) return;
        checking = true; lastCheck = DateTime.UtcNow;
        ThreadPool.QueueUserWorkItem(delegate
        {
            bool ok = false; string err = "";
            try { ok = Updater.Fetch(); } catch (Exception x) { err = x.Message; }
            Ui2(delegate
            {
                checking = false;
                if (say && !ok) MessageBox.Show(this, err == "" ? "You have the newest version." : "Could not check for updates: " + err, Ui.AppName);
                updateReady = ok;
            });
        });
    }
    void Ui2(Action a) { try { BeginInvoke((Action)delegate { if (!IsDisposed && !exiting) a(); }); } catch (InvalidOperationException) { } }

    void LoadSeen()
    {
        try
        {
            string[] l = File.ReadAllLines(Path.Combine(Files.Dir, "seen-" + ids[0] + ".txt"));
            for (int i = 1; i <= 3; i++) seen[i] = long.Parse(l[i - 1]);
        }
        catch { seen[1] = seen[2] = seen[3] = -1; }
    }
    void MarkSeen(int c, long t)
    {
        if (t <= seen[c]) return;
        seen[c] = t;
        try { File.WriteAllLines(Path.Combine(Files.Dir, "seen-" + ids[0] + ".txt"), new string[] { seen[1].ToString(), seen[2].ToString(), seen[3].ToString() }); } catch { }
    }
    void LayoutFoot()
    {
        box.Bounds = new Rectangle(Ui.P(32), Ui.P(14), foot.Width - Ui.P(234), Ui.P(42));
        send.Bounds = new Rectangle(foot.Width - Ui.P(102), Ui.P(13), Ui.P(86), Ui.P(42));
        gif.Bounds = new Rectangle(foot.Width - Ui.P(172), Ui.P(13), Ui.P(60), Ui.P(42));
        hint.Bounds = new Rectangle(Ui.P(28), Ui.P(68), foot.Width - Ui.P(56), Ui.P(22));
        foot.Invalidate();
    }

    // ---- What the server tells us ----
    void Took(int c, string path, object v, bool whole)
    {
        List<Msg> fresh = new List<Msg>();
        if (whole)
        {
            Dictionary<string, object> d = v as Dictionary<string, object>;
            if (d != null) foreach (KeyValuePair<string, object> p in d) Merge(c, p.Key, p.Value as Dictionary<string, object>, fresh);
        }
        else
        {
            string[] p = path.Split(new char[] { '/' });
            Msg m;
            if (p.Length == 1) Merge(c, p[0], v as Dictionary<string, object>, fresh);
            else if (p[1] == "state" && byKey.TryGetValue(p[0], out m))
            {
                if (p.Length == 3) SetState(m, p[2], v);
                else MergeState(m, v as Dictionary<string, object>);
            }
        }
        all.Sort(delegate(Msg x, Msg y) { int r = x.Ms.CompareTo(y.Ms); return r != 0 ? r : string.CompareOrdinal(x.Key, y.Key); });
        bool first = !loaded[c];
        if (whole) loaded[c] = true;
        if (whole && seen[c] < 0)
        {
            long t = 0;
            foreach (Msg m in all) if (m.Conv == c && m.Sent && m.Ms > t) t = m.Ms;
            MarkSeen(c, t);
        }
        foreach (Msg m in all.ToArray()) if (m.Conv == c) SyncPopup(m);
        Msg last = null;
        foreach (Msg m in fresh) if (Unread(m)) last = m;
        if (last != null && !first && !(Looking && side.Selected == c))
            tray.ShowBalloonTip(5000, names[last.From] + (c == 3 ? " to everyone" : ""), GifRef.Label(last.Text), ToolTipIcon.None);
        Refill();
    }
    void Merge(int c, string key, Dictionary<string, object> d, List<Msg> fresh)
    {
        if (d == null) return;                        // it only left the newest 300; keep showing it
        int from = Array.IndexOf(ids, Json.Str(d, "from"));
        long ms;
        if (from < 0 || !long.TryParse(Json.Str(d, "time"), out ms)) return;
        Msg m;
        if (!byKey.TryGetValue(key, out m)) { m = new Msg(); m.Key = key; byKey[key] = m; all.Add(m); fresh.Add(m); }
        m.Conv = c; m.From = from; m.Ms = ms; m.Sent = true; m.Failed = false;
        m.Text = Json.Str(d, "text").Replace("\r\n", "\n").Replace("\n", "\r\n");
        object st;
        if (d.TryGetValue("state", out st)) MergeState(m, st as Dictionary<string, object>);
    }
    void MergeState(Msg m, Dictionary<string, object> d) { if (d != null) foreach (KeyValuePair<string, object> p in d) SetState(m, p.Key, p.Value); }
    void SetState(Msg m, string id, object v)
    {
        int i = Array.IndexOf(ids, id), s;
        if (i < 0 || v == null || !int.TryParse(v.ToString(), out s) || s < 1 || s > 3) return;
        if (i == 0 && answered.Contains(m.Key)) { m.State[0] = 3; return; }
        m.State[i] = s;
    }
    void SyncPopup(Msg m)
    {
        PopupForm open = null;
        foreach (PopupForm p in pops) if (p.M == m) open = p;
        if (open == null && (m.State[0] == 1 || m.State[0] == 2))
        {
            if (m.State[0] == 2) SetMine(m, 1);       // the 5 minutes ended with the app closed
            Pop(m);
        }
        else if (open != null && m.State[0] == 3) { pops.Remove(open); open.Finish(); }   // answered on another computer
    }
    void Refused(Op o, string why)
    {
        Msg m;
        if (byKey.TryGetValue(o.Key, out m) && o.Text != "") m.Failed = true;
        foreach (string k in o.Answers)
        {
            answered.Remove(k);
            if (byKey.TryGetValue(k, out m)) { m.State[0] = 1; SyncPopup(m); }
        }
        if (o.Text != "") notice = "A message was not sent (" + why + ").";
        Refill();
    }

    // ---- What this person does ----
    void Open(int c)
    {
        side.Selected = c;
        notice = "";
        Refill();
        head.Invalidate();
        box.Focus();
    }
    bool Looking { get { return Visible && WindowState != FormWindowState.Minimized && Form.ActiveForm == this; } }
    bool Unread(Msg m) { return m.From != 0 && m.State[0] == 0 && m.Ms > seen[m.Conv]; }
    bool PendingForMe(Msg m) { return m.From != 0 && (m.State[0] == 1 || m.State[0] == 2); }
    protected override void OnActivated(EventArgs e) { base.OnActivated(e); if (net != null) Refill(); }
    void Refill()
    {
        int sel = side.Selected;
        List<Msg> cur = new List<Msg>();
        for (int c = 1; c <= 3; c++) { side.Preview[c] = loaded[c] ? "No messages yet" : ""; side.When[c] = ""; side.Unread[c] = 0; }
        if (Looking) foreach (Msg m in all) if (m.Conv == sel && Unread(m)) MarkSeen(sel, m.Ms);
        foreach (Msg m in all)
        {
            if (m.Conv == sel) cur.Add(m);
            if (Unread(m)) side.Unread[m.Conv]++;
            side.Preview[m.Conv] = (m.From == 0 ? "You: " : m.Conv == 3 ? names[m.From] + ": " : "") + GifRef.Label(m.Text).Replace("\r\n", " ");
            side.When[m.Conv] = m.Time.Date == DateTime.Today ? m.Time.ToString("h:mm tt") : m.Time.ToString("MMM d");
        }
        side.Invalidate();
        chat.Set(cur, names, sel != shownConv || cur.Count != shownCount);
        shownConv = sel; shownCount = cur.Count;
        Hint();
    }
    void Hint()
    {
        string s; bool alert = false;
        bool waiting = false;
        foreach (Msg m in all) if (m.Conv == side.Selected && PendingForMe(m)) waiting = true;
        if (notice != "") { s = notice; alert = true; }
        else if (!(linked[1] && linked[2] && linked[3]))
        {
            alert = loaded[1] && loaded[2] && loaded[3];
            s = alert ? "No connection. Trying again. Messages you send will go out when it is back." : "Connecting...";
        }
        else if (waiting) s = "Your next message here will answer " + (side.Selected == 3 ? "the group" : names[side.Selected]) + ".";
        else s = "Signed in as " + names[0] + ". Messages stay on the other person's screen until they answer or close them.";
        hint.ForeColor = alert ? Ui.Red : Ui.Muted;
        hint.Text = s;
    }
    void Pop(Msg m)
    {
        int open = 0;
        foreach (PopupForm f in pops) if (f.Visible) open++;
        PopupForm p = new PopupForm(m, names, open % 6, PopAnswered, delegate(PopupForm f, int s) { SetMine(f.M, s); Refill(); });
        string half;
        if (drafts.TryGetValue(m.Key, out half)) { p.Draft = half; drafts.Remove(m.Key); }
        pops.Add(p);
        p.Show();
    }
    void SetMine(Msg m, int s)
    {
        m.State[0] = s;
        if (m.Key == "") return;                      // the preview
        Op o = new Op();
        o.Chat = chats[m.Conv]; o.Key = m.Key; o.State = s;
        net.Send(o);
    }
    void PopAnswered(PopupForm p, string text)
    {
        pops.Remove(p);
        if (p.M.Key == "") return;                    // the preview
        if (text == null)                             // closed with the X: nothing to send back
        {
            answered.Add(p.M.Key);
            SetMine(p.M, 3);
            Refill();
            return;
        }
        Say(p.M.Conv, text, new Msg[] { p.M });
    }
    Msg AddLocal(int c, Op o)
    {
        Msg m = new Msg();
        m.Key = o.Key; m.Conv = c; m.Text = o.Text; m.Ms = o.Time; m.Sent = false;
        foreach (string a in o.Ask) m.State[Array.IndexOf(ids, a)] = 1;
        byKey[m.Key] = m; all.Add(m);
        return m;
    }
    // Answers do not need an answer back, so they do not pop up on the other side.
    void Say(int c, string text, Msg[] answers)
    {
        Op o = new Op();
        o.Chat = chats[c]; o.Key = Net.NewKey(); o.Text = text; o.Time = Web.Now;
        foreach (Msg m in answers) { m.State[0] = 3; answered.Add(m.Key); o.Answers.Add(m.Key); }
        if (answers.Length == 0) for (int i = 1; i <= 2; i++) if (c == 3 || c == i) o.Ask.Add(ids[i]);
        AddLocal(c, o);
        notice = "";
        net.Send(o);
        Refill();
    }
    void SendNow()
    {
        string s = box.Text.Trim();
        if (s.Length == 0) { box.Focus(); return; }
        box.Clear();
        SendText(side.Selected, s);
    }
    void SendText(int c, string s)
    {
        List<Msg> mine = new List<Msg>();
        foreach (Msg m in all) if (m.Conv == c && PendingForMe(m)) mine.Add(m);
        foreach (PopupForm p in pops.ToArray()) if (mine.Contains(p.M)) { pops.Remove(p); p.Finish(); }
        Say(c, s, mine.ToArray());
    }
    void SettingsMenu()
    {
        ContextMenuStrip m = new ContextMenuStrip();
        m.Items.Add("Put an icon on my desktop", null, delegate { Do(delegate { Setup.AddDesktopIcon(); }, "Done. Look for Link Messenger on your desktop."); });
        bool on = Setup.StartsWithWindows;
        ToolStripMenuItem st = new ToolStripMenuItem("Open when Windows starts");
        st.Checked = on;
        st.Click += delegate { Do(delegate { Setup.SetStartup(!on); }, on ? "It will no longer open when Windows starts. You won't get pop-ups until you open it." : "It will now open when Windows starts."); };
        m.Items.Add(st);
        m.Items.Add("Preview a pop-up", null, delegate
        {
            Msg x = new Msg();
            x.Conv = x.From = 1; x.Ms = Web.Now; x.Text = "This is a preview. Only you can see it."; x.State[0] = 1;
            Pop(x);
        });
        m.Items.Add(new ToolStripSeparator());
        Version v = Updater.Mine;
        m.Items.Add("Check for updates (you have " + v.Major + "." + v.Minor + "." + v.Build + ")", null, delegate { Check(true); });
        m.Items.Add("Sign out", null, delegate { SignOut(); });
        m.Items.Add("Exit", null, delegate { ExitApp(); });
        m.Show(more, new Point(0, 0), ToolStripDropDownDirection.AboveRight);
    }
    void Do(Action a, string ok)
    {
        try { a(); MessageBox.Show(this, ok, Ui.AppName); }
        catch (Exception x) { MessageBox.Show(this, "That did not work: " + x.Message, Ui.AppName); }
    }
    void SignOut()
    {
        string extra = net.Waiting.Length > 0 ? "\n\nSome messages have not been sent yet and will be lost." : "";
        if (MessageBox.Show(this, "Sign out? You won't get pop-ups on this computer until you sign in again." + extra, Ui.AppName, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
        net.Clear();
        GoToLogin("");
    }
    void GoToLogin(string message)
    {
        if (exiting) return;
        Files.Delete("session.dat");
        Back = message;
        Shut();
    }
    public void Restore()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        TopMost = true; TopMost = false;              // bring it in front of other windows
        Activate();
        box.Focus();
        Refill();
    }
    void ExitApp() { Shut(); }
    void Shut()
    {
        if (exiting) return;
        exiting = true;
        PopupForm.AppExiting = true;
        net.Stop(); askTimer.Stop();
        foreach (PopupForm p in pops.ToArray()) p.Finish();
        pops.Clear();
        tray.Visible = false;
        Close();
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            if (!toldTray) { toldTray = true; tray.ShowBalloonTip(4000, "Still running", "You will still get pop-ups. Open Link Messenger again any time to bring it back.", ToolTipIcon.Info); }
            return;
        }
        PopupForm.AppExiting = true;
        tray.Visible = false;
        base.OnFormClosing(e);
    }
}

static class Program
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int id);
    static bool told;
    static string AskFile { get { return Path.Combine(Files.Dir, "open.txt"); } }
    // Did someone open the app again while it was already running?
    public static bool Asked()
    {
        if (!File.Exists(AskFile)) return false;
        try { File.Delete(AskFile); return true; } catch { return false; }
    }
    static void Fail(Exception x)
    {
        try
        {
            File.WriteAllText(Path.Combine(Files.Dir, "error.txt"), DateTime.Now + "\r\n" + Environment.OSVersion + "\r\n.NET " + Environment.Version + "\r\n\r\n" + x);
        }
        catch { }
        if (told) return;
        told = true;
        string t = x.ToString();
        MessageBox.Show("Link Messenger hit a problem. Please send a picture of this message.\n\n" +
            (t.Length > 900 ? t.Substring(0, 900) : t), Ui.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
    [STAThread]
    static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Fail(e.Exception); };
        AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) { Fail(e.ExceptionObject as Exception ?? new Exception("Unknown error")); };
        bool quiet = Array.IndexOf(args, "--quiet") >= 0, updated = Array.IndexOf(args, "--updated") >= 0;
        try { Run(quiet, updated, Array.IndexOf(args, "--small") >= 0, Array.IndexOf(args, "--behind") >= 0); }
        catch (Exception x) { if (!(updated && Updater.GoBack())) Fail(x); }
    }
    static void Run(bool quiet, bool updated, bool small, bool behind)
    {
#if BROKEN
        throw new Exception("Test: this version can't start");
#endif
        // Opened from an old download while a newer version is installed: use the newer one.
        if (!updated && !Setup.IsMe && Updater.Of(Setup.Exe) > Updater.Mine) { Updater.Start(quiet ? "--quiet" : ""); return; }
        bool first;
        using (Mutex mx = new Mutex(true, "LinkMessenger_SingleInstance", out first))
        {
            if (!first && updated)                    // the version before this one is still closing
                try { first = mx.WaitOne(20000); } catch (AbandonedMutexException) { first = true; }
#if TEST
            first = Environment.GetEnvironmentVariable("LM_SECOND") != "1";
#endif
            if (!first)
            {
                if (quiet) return;
                try { AllowSetForegroundWindow(-1); } catch { }
                try { File.WriteAllText(AskFile, "open"); } catch { }
                for (int i = 0; i < 30 && File.Exists(AskFile); i++) Thread.Sleep(100);
                return;
            }
            Asked();
            try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Ui.S = Math.Max(1f, g.DpiX / 96f);
            Web.Init();
            Mutex old;
            if (Mutex.TryOpenExisting("LinkMessengerTest_SingleInstance", out old))
            {
                old.Dispose();
                MessageBox.Show("The old test version is still running.\n\nRight-click its icon near the clock and choose Exit, so you don't mix them up.", Ui.AppName);
            }
            Session s = Session.Load();
            string message = "";
            while (true)
            {
                if (s == null)
                {
                    using (LoginForm l = new LoginForm(message))
                    using (System.Windows.Forms.Timer t = new System.Windows.Forms.Timer())
                    {
                        LoginForm w = l;
                        t.Interval = 200;
                        t.Tick += delegate { if (Asked()) { w.WindowState = FormWindowState.Normal; w.TopMost = true; w.TopMost = false; w.Activate(); } };
                        t.Start();
                        Application.Run(l);
                        s = l.Result;
                    }
                    if (s == null) return;
                    quiet = small = behind = false;
                }
                using (ApplicationContext run = new ApplicationContext())
                using (MainForm f = new MainForm(s))
                {
                    f.FormClosed += delegate { run.ExitThread(); };
                    f.Behind = small || behind;
                    if (small) f.WindowState = FormWindowState.Minimized;
                    if (!quiet) f.Show();             // started by Windows: stay in the background, pop-ups still show
                    f.Behind = false;
                    Application.Run(run);
                    if (f.Back == null) return;
                    message = f.Back; s = null;
                }
            }
        }
    }
}
