using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

// Looks for a newer version on the company's GitHub page and puts it in place.
static class Updater
{
#if TEST
    static readonly string Raw = Environment.GetEnvironmentVariable("LM_TEST_SERVER") + "/raw/";
    static readonly string Git = Environment.GetEnvironmentVariable("LM_TEST_SERVER") + "/git/info/refs";
#else
    const string Raw = "https://raw.githubusercontent.com/LNYRTEAM/link-messenger/";
    const string Git = "https://github.com/LNYRTEAM/link-messenger.git/info/refs?service=git-upload-pack";
#endif
    static readonly object gate = new object();
    static string seenPage = "";                      // the last state of the page that had nothing new for us

    // GitHub can keep handing out an old "main" for 5 minutes. Asking for the exact current state avoids that wait.
    static string Page()
    {
        try
        {
            foreach (string line in Web.Call("GET", Git, null, null).Split(new char[] { '\n' }))
            {
                int i = line.IndexOf(" refs/heads/main");
                if (i < 40) continue;
                string id = line.Substring(i - 40, 40);
                bool ok = true;
                foreach (char c in id) if ("0123456789abcdef".IndexOf(c) < 0) ok = false;
                if (ok) return id;
            }
        }
        catch (ApiError) { }
        return "main";
    }
    public static string Notes = "";
    public static Version Mine { get { return Assembly.GetExecutingAssembly().GetName().Version; } }
    public static Version Of(string exe) { try { return AssemblyName.GetAssemblyName(exe).Version; } catch { return new Version(0, 0); } }
    static string New { get { return Setup.Exe + ".new"; } }
    static string Old { get { return Setup.Exe + ".old"; } }
    static string Skip { get { return Path.Combine(Files.Dir, "skip.txt"); } }

    // Runs on a background thread. True when a checked, newer version is on this computer and ready to use.
    public static bool Fetch()
    {
        lock (gate)
        {
            string page = Page(), Home = Raw + page + "/release/";
            if (page != "main" && page == seenPage) return false;
            Dictionary<string, object> d = Json.Dict(Web.Call("GET", Home + "latest.json", null, null));
            Version v = new Version(Json.Str(d, "version"));
            string sum = Json.Str(d, "sha256").ToLowerInvariant();
            if (v <= Mine) { seenPage = page; return false; }
            try { if (File.ReadAllText(Skip).Trim() == v.ToString()) return false; } catch { }
            Notes = Json.Str(d, "notes");
            Directory.CreateDirectory(Path.GetDirectoryName(New));
            if (!File.Exists(New) || Sum(File.ReadAllBytes(New)) != sum)
            {
                byte[] b;
                HttpWebRequest q = (HttpWebRequest)WebRequest.Create(Home + "LinkMessenger-" + v + ".exe");
                q.Timeout = q.ReadWriteTimeout = 30000; q.UserAgent = "LinkMessenger";
                using (WebResponse r = q.GetResponse())
                using (Stream s = r.GetResponseStream())
                using (MemoryStream m = new MemoryStream()) { s.CopyTo(m); b = m.ToArray(); }
                if (Sum(b) != sum) throw new IOException("The update did not arrive complete.");
                File.WriteAllBytes(New, b);
            }
            if (Of(New) != v) { File.Delete(New); throw new IOException("The update has the wrong version."); }
            return true;
        }
    }
    static string Sum(byte[] b)
    {
        using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
    }
    // Windows lets a running program be renamed, so the new one can take its place.
    public static void Swap(string how)
    {
        File.Delete(Old);
        if (File.Exists(Setup.Exe)) File.Move(Setup.Exe, Old);
        try { File.Move(New, Setup.Exe); }
        catch { if (File.Exists(Old)) File.Move(Old, Setup.Exe); throw; }
        try { File.WriteAllText(Path.Combine(Files.Dir, "notes.txt"), Notes); } catch { }
        try { Start("--updated" + how); }
        catch { File.Delete(Setup.Exe); if (File.Exists(Old)) File.Move(Old, Setup.Exe); throw; }
    }
    public static void Start(string args)
    {
#if TEST
        Process.Start(new ProcessStartInfo("mono", "\"" + Setup.Exe + "\" " + args) { UseShellExecute = false });
#else
        Process.Start(new ProcessStartInfo(Setup.Exe, args) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(Setup.Exe) });
#endif
    }
    // The new version could not start: go back to the one before it and don't try that version again.
    public static bool GoBack()
    {
        try
        {
            if (!File.Exists(Old)) return false;
            File.WriteAllText(Skip, Mine.ToString());
            string bad = Setup.Exe + ".bad";
            File.Delete(bad);
            File.Move(Setup.Exe, bad);
            File.Move(Old, Setup.Exe);
            Start("--updated");
            return true;
        }
        catch { return false; }
    }
    public static string TakeNotes()
    {
        string f = Path.Combine(Files.Dir, "notes.txt");
        try { string s = File.ReadAllText(f); File.Delete(f); return s; } catch { return ""; }
    }
}
