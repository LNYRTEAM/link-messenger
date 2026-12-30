using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

static class Json
{
    public static string To(object o) { JavaScriptSerializer s = new JavaScriptSerializer(); s.MaxJsonLength = int.MaxValue; return s.Serialize(o); }
    public static object From(string t) { JavaScriptSerializer s = new JavaScriptSerializer(); s.MaxJsonLength = int.MaxValue; return s.DeserializeObject(t); }
    public static Dictionary<string, object> Dict(string t) { return From(t) as Dictionary<string, object> ?? new Dictionary<string, object>(); }
    public static string Str(Dictionary<string, object> d, string k) { object v; return d != null && d.TryGetValue(k, out v) && v != null ? v.ToString() : ""; }
}

// The server answered, but said no.
class ApiError : Exception
{
    public readonly int Status;
    public ApiError(int status, string message) : base(message) { Status = status; }
}

static class Files
{
    public static string Dir
    {
        get
        {
            string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LinkMessenger");
            Directory.CreateDirectory(d);
            return d;
        }
    }
    static string At(string name) { return Path.Combine(Dir, name); }
    // Encrypted by Windows, so only this Windows user on this computer can read it.
    public static void SaveSecret(string name, string text)
    {
        File.WriteAllBytes(At(name), ProtectedData.Protect(Encoding.UTF8.GetBytes(text), null, DataProtectionScope.CurrentUser));
    }
    public static string LoadSecret(string name)
    {
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(At(name)), null, DataProtectionScope.CurrentUser)); }
        catch { return ""; }
    }
    public static void Delete(string name) { try { File.Delete(At(name)); } catch { } }
}

static class Web
{
#if TEST
    static readonly string T = Environment.GetEnvironmentVariable("LM_TEST_SERVER");
    static readonly string Accounts = T + "/v1/accounts:", Tokens = T + "/v1/token";
    public static readonly string Db = T + "/db";
#else
    const string Accounts = "https://identitytoolkit.googleapis.com/v1/accounts:";
    const string Tokens = "https://securetoken.googleapis.com/v1/token";
    public const string Db = "https://link-messenger-b9703-default-rtdb.firebaseio.com";
#endif
    // Names the project. It is not a password; the database rules decide who gets in.
    const string Key = "AIzaSyBdYuC9rn8q748rjEg-cgie8_krSYT6IAg";
    static long clockOffset;                          // server time minus this computer's time, in ms

    public static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    public static long Now { get { return (long)(DateTime.UtcNow - Epoch).TotalMilliseconds + Interlocked.Read(ref clockOffset); } }

    public static void Init()
    {
        ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;   // TLS 1.2
        ServicePointManager.DefaultConnectionLimit = 20;
        ServicePointManager.Expect100Continue = false;
        ThreadPool.SetMinThreads(32, 32);             // GIF previews load side by side
    }
    public static ApiError Error(WebException x)
    {
        HttpWebResponse r = x.Response as HttpWebResponse;
        if (r == null) return null;
        string body = "";
        try { using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd(); } catch { }
        string msg = body;
        try
        {
            object e = Json.Dict(body)["error"];
            msg = e is string ? (string)e : Json.Str(e as Dictionary<string, object>, "message");
        }
        catch { }
        return new ApiError((int)r.StatusCode, msg);
    }
    public static string Call(string method, string url, string body, string type)
    {
        HttpWebRequest q = (HttpWebRequest)WebRequest.Create(url);
        q.Method = method; q.Timeout = 20000; q.ReadWriteTimeout = 20000; q.UserAgent = "LinkMessenger";
        try
        {
            if (body != null)
            {
                byte[] b = Encoding.UTF8.GetBytes(body);
                q.ContentType = type; q.ContentLength = b.Length;
                using (Stream s = q.GetRequestStream()) s.Write(b, 0, b.Length);
            }
            using (HttpWebResponse r = (HttpWebResponse)q.GetResponse())
            using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
            {
                DateTime d;
                if (DateTime.TryParse(r.Headers["Date"], null, System.Globalization.DateTimeStyles.AdjustToUniversal, out d))
                    Interlocked.Exchange(ref clockOffset, (long)(d - DateTime.UtcNow).TotalMilliseconds);
                return sr.ReadToEnd();
            }
        }
        catch (WebException x) { ApiError e = Error(x); if (e != null) throw e; throw; }
    }
    public static Dictionary<string, object> Account(string what, params object[] kv)
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
        return Json.Dict(Call("POST", Accounts + what + "?key=" + Key, Json.To(d), "application/json"));
    }
    public static Dictionary<string, object> Refresh(string token)
    {
        return Json.Dict(Call("POST", Tokens + "?key=" + Key, "grant_type=refresh_token&refresh_token=" + Uri.EscapeDataString(token), "application/x-www-form-urlencoded"));
    }
}

// Who is signed in on this computer.
class Session
{
    public string Email = "", RefreshToken = "";
    string id = "";
    DateTime good = DateTime.MinValue;
    readonly object gate = new object();

    public static Session Load()
    {
        string t = Files.LoadSecret("session.dat");
        if (t == "") return null;
        try
        {
            Dictionary<string, object> d = Json.Dict(t);
            Session s = new Session();
            s.Email = Json.Str(d, "email"); s.RefreshToken = Json.Str(d, "refresh");
            return People.IndexOf(s.Email) >= 0 && s.RefreshToken != "" ? s : null;
        }
        catch { return null; }
    }
    public void Save()
    {
        Dictionary<string, object> d = new Dictionary<string, object>();
        d["email"] = Email; d["refresh"] = RefreshToken;
        Files.SaveSecret("session.dat", Json.To(d));
    }
    public string IdToken(string bad)                 // pass the token that was refused to get a fresh one
    {
        lock (gate)
        {
            if (id != "" && id != bad && DateTime.UtcNow < good) return id;
            Dictionary<string, object> d = Web.Refresh(RefreshToken);
            id = Json.Str(d, "id_token");
            int s; if (!int.TryParse(Json.Str(d, "expires_in"), out s)) s = 3600;
            good = DateTime.UtcNow.AddSeconds(Math.Max(30, s - 300));
            string r = Json.Str(d, "refresh_token");
            if (r != "" && r != RefreshToken) { RefreshToken = r; try { Save(); } catch { } }
            return id;
        }
    }
}

static class People
{
    public const string Domain = "@linknyrealty.com";
    public static readonly string[] Ids = { "artan", "klea", "valon" };
    public static readonly string[] Names = { "Artan", "Klea", "Valon" };
    public static int IndexOf(string email)
    {
        for (int i = 0; i < 3; i++) if (string.Equals(email, Ids[i] + Domain, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}

// One thing to send. Kept on disk (encrypted) until the server has it.
class Op
{
    public string Chat = "", Key = "", Text = "";     // Text "" means: only change my state on Key
    public int State;
    public long Time;
    public List<string> Ask = new List<string>();     // who has to answer
    public List<string> Answers = new List<string>(); // messages this one answers
}

class Net
{
    readonly Session who;
    readonly string me;
    readonly LinkedList<Op> queue = new LinkedList<Op>();
    readonly object gate = new object();
    readonly List<HttpWebRequest> open = new List<HttpWebRequest>();
    volatile bool stop;

    // All of these are raised on background threads.
    public Action<string, string, object, bool> Data = delegate { };   // chat, path, value, whole snapshot
    public Action<string, bool> Link = delegate { };                   // chat, connected
    public Action<Op, string> Refused = delegate { };
    public Action<string> SignedOut = delegate { };

    public Net(Session s) { who = s; me = People.Ids[People.IndexOf(s.Email)]; Load(); }
    public Op[] Waiting { get { lock (gate) { Op[] a = new Op[queue.Count]; queue.CopyTo(a, 0); return a; } } }

    public void Start(string[] chats)
    {
        foreach (string c in chats) { string chat = c; Run(delegate { Listen(chat); }); }
        Run(Work);
    }
    static void Run(ThreadStart a) { Thread t = new Thread(a); t.IsBackground = true; t.Start(); }
    public void Stop()
    {
        stop = true;
        lock (gate) Monitor.PulseAll(gate);
        lock (open) foreach (HttpWebRequest r in open) { HttpWebRequest q = r; ThreadPool.QueueUserWorkItem(delegate { try { q.Abort(); } catch { } }); }
    }
    public void Clear() { lock (gate) queue.Clear(); Files.Delete("outbox.dat"); }
    public static string NewKey()
    {
        const string abc = "abcdefghijklmnopqrstuvwxyz0123456789";
        byte[] b = new byte[10];
        using (RandomNumberGenerator g = RandomNumberGenerator.Create()) g.GetBytes(b);
        StringBuilder s = new StringBuilder(Web.Now.ToString("D14") + "-");
        foreach (byte x in b) s.Append(abc[x % 36]);
        return s.ToString();
    }
    public void Send(Op o) { lock (gate) { queue.AddLast(o); Save(); Monitor.PulseAll(gate); } }

    void Save()
    {
        try
        {
            if (queue.Count == 0) { Files.Delete("outbox.dat"); return; }
            Dictionary<string, object> d = new Dictionary<string, object>();
            List<object> ops = new List<object>();
            foreach (Op o in queue)
            {
                Dictionary<string, object> x = new Dictionary<string, object>();
                x["chat"] = o.Chat; x["key"] = o.Key; x["text"] = o.Text; x["state"] = o.State; x["time"] = o.Time; x["ask"] = o.Ask; x["answers"] = o.Answers;
                ops.Add(x);
            }
            d["who"] = me; d["ops"] = ops;
            Files.SaveSecret("outbox.dat", Json.To(d));
        }
        catch { }
    }
    void Load()
    {
        try
        {
            string t = Files.LoadSecret("outbox.dat");
            if (t == "") return;
            Dictionary<string, object> d = Json.Dict(t);
            if (Json.Str(d, "who") != me) return;
            foreach (object v in (IEnumerable)d["ops"])
            {
                Dictionary<string, object> x = (Dictionary<string, object>)v;
                Op o = new Op();
                o.Chat = Json.Str(x, "chat"); o.Key = Json.Str(x, "key"); o.Text = Json.Str(x, "text");
                o.State = int.Parse(Json.Str(x, "state")); o.Time = long.Parse(Json.Str(x, "time"));
                foreach (object k in (IEnumerable)x["ask"]) o.Ask.Add((string)k);
                foreach (object k in (IEnumerable)x["answers"]) o.Answers.Add((string)k);
                queue.AddLast(o);
            }
        }
        catch { }
    }

    string Url(string chat, string rest, string token, string extra)
    {
        return Web.Db + "/chats/" + chat + "/messages" + rest + ".json?auth=" + Uri.EscapeDataString(token) + extra;
    }
    static bool Denied(ApiError e) { return e.Status == 401 || e.Status == 403; }
    static bool TryLater(ApiError e) { return e.Status >= 500 || e.Status == 429 || e.Status == 408; }
    // A refused refresh token means the password changed or the account was removed.
    static bool LoginGone(ApiError e) { return e.Status == 400 && (e.Message.Contains("TOKEN") || e.Message.Contains("USER_")); }

    void Work()
    {
        int wait = 1;
        while (!stop)
        {
            Op o;
            lock (gate)
            {
                while (queue.Count == 0 && !stop) Monitor.Wait(gate);
                if (stop) return;
                o = queue.First.Value;
            }
            string refused = null;
            try { refused = Deliver(o); wait = 1; }
            catch (ApiError e)
            {
                if (LoginGone(e)) { if (!stop) SignedOut(e.Message); return; }
                if (TryLater(e)) { Pause(wait); wait = Math.Min(20, wait * 2); continue; }
                refused = e.Message;
            }
            catch (Exception) { Pause(wait); wait = Math.Min(20, wait * 2); continue; }
            if (stop) return;
            lock (gate) { if (queue.Count > 0 && queue.First.Value == o) queue.RemoveFirst(); Save(); }
            if (refused != null) Refused(o, refused);
        }
    }
    void Pause(int seconds) { for (int i = 0; i < seconds * 5 && !stop; i++) Thread.Sleep(200); }

    // Returns null when the server has it, or the reason it was refused.
    string Deliver(Op o)
    {
        string token = who.IdToken(null);
        for (int attempt = 0; ; attempt++)
        {
            try { Put(o, token); return null; }
            catch (ApiError e)
            {
                if (!Denied(e)) throw;
                token = who.IdToken(token);
                if (o.Text == "")
                {
                    // Already answered, or the token had expired.
                    if (attempt > 0) return null;
                    continue;
                }
                // An earlier try may have arrived even though the reply to it got lost.
                if (Web.Call("GET", Url(o.Chat, "/" + o.Key, token, ""), null, null).Trim() != "null") return null;
                foreach (string k in o.Answers.ToArray())
                    if (Web.Call("GET", Url(o.Chat, "/" + k + "/state/" + me, token, ""), null, null).Trim() == "3") o.Answers.Remove(k);
                if (attempt > 0) return e.Message;
            }
        }
    }
    void Put(Op o, string token)
    {
        if (o.Text == "")
        {
            Web.Call("PUT", Url(o.Chat, "/" + o.Key + "/state/" + me, token, "&print=silent"), o.State.ToString(), "application/json");
            return;
        }
        Dictionary<string, object> now = new Dictionary<string, object>(), m = new Dictionary<string, object>(), all = new Dictionary<string, object>();
        now[".sv"] = "timestamp";
        m["from"] = me; m["text"] = o.Text; m["time"] = now;
        if (o.Ask.Count > 0)
        {
            Dictionary<string, object> st = new Dictionary<string, object>();
            foreach (string p in o.Ask) st[p] = 1;
            m["state"] = st;
        }
        all[o.Key] = m;
        foreach (string k in o.Answers) all[k + "/state/" + me] = 3;
        Web.Call("PATCH", Url(o.Chat, "", token, "&print=silent"), Json.To(all), "application/json");
    }

    // Keeps one connection open per chat; the server pushes every change through it.
    void Listen(string chat)
    {
        int wait = 1, denied = 0;
        string bad = null;
        while (!stop)
        {
            HttpWebRequest q = null;
            try
            {
                string token = who.IdToken(bad);
                bad = null;
                q = (HttpWebRequest)WebRequest.Create(Url(chat, "", token, "&orderBy=%22%24key%22&limitToLast=300"));
                q.Accept = "text/event-stream"; q.UserAgent = "LinkMessenger";
                q.Timeout = 20000; q.ReadWriteTimeout = 75000;     // the server says something at least every 30 seconds
                q.ConnectionGroupName = chat;
                lock (open) open.Add(q);
                if (stop) return;
                using (HttpWebResponse r = (HttpWebResponse)q.GetResponse())
                using (StreamReader sr = new StreamReader(r.GetResponseStream(), Encoding.UTF8))
                {
                    string ev = "", line;
                    StringBuilder data = new StringBuilder();
                    while (!stop && (line = sr.ReadLine()) != null)
                    {
                        if (line.StartsWith("event:")) ev = line.Substring(6).Trim();
                        else if (line.StartsWith("data:")) data.Append(line.Substring(5));
                        else if (line == "")
                        {
                            if (ev == "put" || ev == "patch") { Took(chat, ev, data.ToString()); Link(chat, true); wait = 1; denied = 0; }
                            if (ev == "auth_revoked" || ev == "cancel") { bad = token; break; }
                            ev = ""; data.Length = 0;
                        }
                    }
                }
            }
            catch (WebException x)
            {
                ApiError e = Web.Error(x);
                if (e != null && Denied(e)) { bad = ""; try { bad = who.IdToken(null); } catch { } denied++; }
            }
            catch (ApiError e) { if (LoginGone(e)) { if (!stop) SignedOut(e.Message); return; } }
            catch (Exception) { }
            finally { if (q != null) lock (open) open.Remove(q); try { if (q != null) q.Abort(); } catch { } }
            if (stop) return;
            Link(chat, false);
            if (denied == 3) { SignedOut("NO_ACCESS"); return; }
            Pause(wait);
            wait = Math.Min(20, wait * 2);
        }
    }
    void Took(string chat, string ev, string json)
    {
        Dictionary<string, object> d = Json.Dict(json);
        string path = Json.Str(d, "path").Trim('/');
        object v; d.TryGetValue("data", out v);
        if (ev == "put") { Data(chat, path, v, path == ""); return; }
        Dictionary<string, object> many = v as Dictionary<string, object>;
        if (many != null) foreach (KeyValuePair<string, object> p in many) Data(chat, (path + "/" + p.Key).Trim('/'), p.Value, false);
    }
}
