// Hallow Printer - its own updates from GitHub (the family's updater): asks first, checks the download's SHA-256 before installing.
// No sign-in, no tokens: the public API only. Test mode: the GitHub API is the tests' stand-in on this PC, and nothing is installed.
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text;

namespace HallowPrinter
{
    [DataContract] public class GhAsset
    {
        [DataMember(Name = "name")] public string Name;
        [DataMember(Name = "browser_download_url")] public string Url;
        [DataMember(Name = "digest")] public string Digest;   // "sha256:..."
        [DataMember(Name = "size")] public long Size;
    }
    [DataContract] public class GhRelease
    {
        [DataMember(Name = "tag_name")] public string Tag;
        [DataMember(Name = "body")] public string Notes;
        [DataMember(Name = "assets")] public GhAsset[] Assets;
        public Version Version { get { Version v; return Version.TryParse((Tag ?? "").TrimStart('v', 'V'), out v) ? v : new Version(0, 0); } }
        public GhAsset Zip { get { return Assets == null ? null : Assets.FirstOrDefault(a => a.Name != null && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)); } }
        public static GhRelease FromJson(string json)
        {
            try { using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json ?? ""))) return (GhRelease)new DataContractJsonSerializer(typeof(GhRelease)).ReadObject(ms); }
            catch { return null; }
        }
    }

    public static class Updater
    {
        public const string Repo = "Dom428/hallow-printer";
        public static Version Current { get { return typeof(Updater).Assembly.GetName().Version; } }
        public static string Api
        {
            get
            {
                var t = Environment.GetEnvironmentVariable("HALLOW_PRINTER_TEST_GITHUB");
                if (Paths.TestMode) return string.IsNullOrEmpty(t) ? "http://127.0.0.1:9" : t.TrimEnd('/');
                return "https://api.github.com";
            }
        }
        public static GhRelease Latest(INet h)
        {
            var r = h.Send("GET", Api + "/repos/" + Repo + "/releases/latest", null, null, 15000);
            return r.Status == 200 ? GhRelease.FromJson(r.Text) : null;
        }
        public static string Ver(Version v) { return v.Build > 0 ? v.ToString(3) : v.ToString(2); }
        public static bool IsNewer(GhRelease r) { return r != null && r.Zip != null && r.Version > new Version(Current.Major, Current.Minor, Math.Max(0, Current.Build)); }
        public static string Sha256(string file) { using (var f = File.OpenRead(file)) using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant(); }
        // a fresh folder each time (nothing is ever deleted recursively)
        public static string FreshDir(string what)
        {
            var d = Path.Combine(Paths.Work, what + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            Directory.CreateDirectory(d); return d;
        }
        public static string Install(INet h, GhRelease r)
        {
            try
            {
                var a = r.Zip; if (a == null) return "That release has no zip.";
                if (string.IsNullOrEmpty(a.Digest) || !a.Digest.StartsWith("sha256:")) return "The release page didn't give a checksum for the download, so it wasn't used.";
                var dir = FreshDir("self-update"); var zip = Path.Combine(dir, "release.zip");
                var e = h.Download(a.Url, zip); if (e != null) return e;
                if (Sha256(zip) != a.Digest.Substring(7).ToLowerInvariant()) { try { File.Delete(zip); } catch { } return "The download didn't match its published checksum, so it wasn't used."; }
                var x = Path.Combine(dir, "files"); ZipFile.ExtractToDirectory(zip, x);
                var script = Path.Combine(x, "Install.ps1");
                if (!File.Exists(script)) return "The update is missing its installer.";
                if (Paths.TestMode) return null;
                Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + script + "\"") { UseShellExecute = false, CreateNoWindow = true });
                return null;
            }
            catch (Exception e) { return "Update failed: " + Crash.NoPaths(e.Message); }
        }
    }
}
