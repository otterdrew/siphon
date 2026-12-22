using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Siphon
{
    public class NewVersion
    {
        public string Version;
        public string Page;
        public string ExeUrl;
        public long ExeSize;
        /// <summary>SHA-256 that GitHub calculated for the uploaded file.</summary>
        public string ExeHash;
        public bool CanInstall { get { return !String.IsNullOrEmpty(ExeUrl) && ExeSize > 0 && !String.IsNullOrEmpty(ExeHash); } }
    }
    /// <summary>
    /// Looks at Siphon's public GitHub releases at most twice a day and tells the user when a newer one is out.
    /// Nothing is installed until they press Update. Only the version is asked for; nothing about the user is sent.
    /// </summary>
    public static class AppUpdate
    {
        const string Latest = "https://api.github.com/repos/otterdrew/siphon/releases/latest";
        const string Pages = "https://github.com/otterdrew/siphon/releases/", Files = "https://github.com/otterdrew/siphon/releases/download/";
        static readonly string StateFile = Path.Combine(AppPaths.Data, "update.json");
        public class State { public DateTime Checked { get; set; } public string Skipped { get; set; } public DateTime EngineChecked { get; set; } }
        public static State Load() { try { return new JavaScriptSerializer().Deserialize<State>(File.ReadAllText(StateFile)) ?? new State(); } catch { return new State(); } }
        public static void Save(State s) { try { Directory.CreateDirectory(AppPaths.Data); File.WriteAllText(StateFile, new JavaScriptSerializer().Serialize(s), Encoding.UTF8); } catch { } }
        public static string Current { get { return Assembly.GetExecutingAssembly().GetName().Version.ToString(3); } }
        public static bool IsNewer(string candidate, string current)
        {
            Version a, b; return Version.TryParse(Pad(candidate), out a) && Version.TryParse(Pad(current), out b) && a > b;
        }
        static string Pad(string v) { v = (v ?? "").Trim().TrimStart('v', 'V'); int dots = v.Count(c => c == '.'); while (dots++ < 2) v += ".0"; return v; }
        static string Text(IDictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) && v != null ? v.ToString() : ""; }
        /// <summary>Reads GitHub's answer. Addresses outside Siphon's own releases are ignored.</summary>
        public static NewVersion Parse(string json)
        {
            var data = new JavaScriptSerializer { MaxJsonLength = 5000000 }.Deserialize<Dictionary<string, object>>(json); if (data == null) return null;
            string tag = Text(data, "tag_name").TrimStart('v', 'V'); Version ignored; if (!Version.TryParse(Pad(tag), out ignored)) return null;
            string page = Text(data, "html_url"); var found = new NewVersion { Version = tag, Page = page.StartsWith(Pages, StringComparison.OrdinalIgnoreCase) ? page : Pages + "latest" };
            object assets; if (data.TryGetValue("assets", out assets) && assets is IEnumerable)
                foreach (object item in (IEnumerable)assets)
                {
                    var a = item as IDictionary<string, object>; if (Text(a, "name") != "Siphon.exe") continue;
                    string url = Text(a, "browser_download_url"), digest = Text(a, "digest"); long size; Int64.TryParse(Text(a, "size"), out size);
                    if (!url.StartsWith(Files, StringComparison.OrdinalIgnoreCase) || !digest.StartsWith("sha256:")) continue;
                    found.ExeUrl = url; found.ExeSize = size; found.ExeHash = digest.Substring(7).ToLowerInvariant();
                }
            return found;
        }
        public static async Task<NewVersion> Check(CancellationToken token)
        {
            var r = Engine.Request(Latest, "GET"); r.UserAgent = "Siphon/" + Current; r.Accept = "application/vnd.github+json";
            using (var resp = await Engine.GetResponse(r, token).ConfigureAwait(false)) using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return Parse(await reader.ReadToEndAsync().ConfigureAwait(false));
        }
        public static string Hash(string path) { using (var sha = SHA256.Create()) using (var f = File.OpenRead(path)) return String.Concat(sha.ComputeHash(f).Select(b => b.ToString("x2"))); }
        /// <summary>Downloads the new Siphon.exe next to this one, checks it is exactly the file on GitHub, then swaps them. Settings and the bin folder stay.</summary>
        public static async Task Install(NewVersion version, string exe, Action<double> progress, CancellationToken token)
        {
            string fresh = exe + ".new";
            try
            {
                var r = Engine.Request(version.ExeUrl, "GET"); long done = 0;
                using (var resp = await Engine.GetResponse(r, token).ConfigureAwait(false)) using (token.Register(r.Abort)) using (var input = resp.GetResponseStream()) using (var file = File.Create(fresh))
                {
                    var buffer = new byte[1 << 15]; int n;
                    while ((n = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0) { done += n; if (done > version.ExeSize) break; file.Write(buffer, 0, n); progress(100.0 * done / version.ExeSize); }
                }
                if (new FileInfo(fresh).Length != version.ExeSize || Hash(fresh) != version.ExeHash) throw new Exception("The update didn't download correctly, so nothing was changed. Try again.");
                Swap(exe, fresh);
            }
            finally { if (File.Exists(fresh)) { try { File.Delete(fresh); } catch { } } }
        }
        /// <summary>Windows lets a running program be renamed, so the old one steps aside. Puts it back if anything goes wrong.</summary>
        public static void Swap(string exe, string fresh)
        {
            string old = exe + ".old"; if (File.Exists(old)) File.Delete(old);
            File.Move(exe, old);
            try { File.Move(fresh, exe); } catch { File.Move(old, exe); throw; }
        }
        /// <summary>Removes the previous version once it has closed.</summary>
        public static async Task CleanUp(string exe)
        {
            string old = exe + ".old";
            for (int i = 0; i < 10 && File.Exists(old); i++) { try { File.Delete(old); } catch { } if (File.Exists(old)) await Task.Delay(1000).ConfigureAwait(false); }
        }
    }
}
