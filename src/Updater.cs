using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace PdfCad
{
    internal sealed class Release
    {
        public Version Version;
        public string ExeUrl, HashUrl;
    }

    // Memeriksa rilis terbaru di GitHub dan mengganti exe yang sedang berjalan.
    internal static class Updater
    {
        public static Version Current
        {
            get { return typeof(Updater).Assembly.GetName().Version; }
        }

        private static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new WebClient();
            client.Headers[HttpRequestHeader.UserAgent] = "PdfCAD-Updater";
            return client;
        }

        // null bila tidak ada versi yang lebih baru atau build ini tidak terhubung ke repositori.
        public static async Task<Release> Check()
        {
            if (BuildInfo.Repository.Length == 0) return null;

            string json;
            using (var client = Client())
                json = await client.DownloadStringTaskAsync("https://api.github.com/repos/" + BuildInfo.Repository + "/releases/latest");

            var release = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json);
            Version version;
            if (!Version.TryParse(((string)release["tag_name"]).TrimStart('v'), out version)) return null;
            version = new Version(version.Major, version.Minor, Math.Max(version.Build, 0), 0);
            if (version <= Current) return null;

            var assets = ((System.Collections.ArrayList)release["assets"]).Cast<Dictionary<string, object>>()
                .ToDictionary(a => (string)a["name"], a => (string)a["browser_download_url"]);
            if (!assets.ContainsKey("PdfCAD.exe") || !assets.ContainsKey("PdfCAD.exe.sha256")) return null;

            // Hanya unduh dari rilis repositori ini.
            string prefix = "https://github.com/" + BuildInfo.Repository + "/releases/download/";
            if (!assets["PdfCAD.exe"].StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                !assets["PdfCAD.exe.sha256"].StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;

            return new Release { Version = version, ExeUrl = assets["PdfCAD.exe"], HashUrl = assets["PdfCAD.exe.sha256"] };
        }

        public static async Task Install(Release release)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            string fresh = exe + ".new", old = exe + ".old";

            using (var client = Client())
                await client.DownloadFileTaskAsync(release.ExeUrl, fresh);
            string expected;
            using (var client = Client())
                expected = (await client.DownloadStringTaskAsync(release.HashUrl)).Trim().Split(' ')[0];

            string actual;
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(fresh))
                actual = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            {
                File.Delete(fresh);
                throw new InvalidOperationException("File pembaruan rusak (hash tidak cocok).");
            }

            // Windows mengizinkan exe yang sedang berjalan diganti nama, tetapi tidak ditimpa.
            File.Delete(old);
            File.Move(exe, old);
            try { File.Move(fresh, exe); }
            catch
            {
                File.Move(old, exe);
                throw;
            }
            Process.Start(exe);
        }

        public static void RemoveOldVersion()
        {
            try { File.Delete(Process.GetCurrentProcess().MainModule.FileName + ".old"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
