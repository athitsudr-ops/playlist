using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace EmuLauncher
{
    // Looks for a newer release on GitHub and hands over to its setup, which replaces the program in this very folder.
    // Only runs when asked to; library, covers, games and emulators are not touched.
    static class Update
    {
        internal const string Page = "https://github.com/athitsudr-ops/playlist/releases/latest";
        internal static string Feed = "https://api.github.com/repos/athitsudr-ops/playlist/releases/latest";
        internal static string Files = "https://github.com/athitsudr-ops/playlist/releases/download/"; // nothing from anywhere else is accepted
        const string SetupName = "PlaylistSetup.exe", TempName = "Playlist-update-";
        const long MaxBytes = 300L << 20;

        public class Release
        {
            public Version Version;
            public string Url, Hash;
            public long Size;
        }

        public static Version Current
        {
            get { var v = typeof(Update).Assembly.GetName().Version; return new Version(v.Major, v.Minor, v.Build); }
        }

        static HttpWebResponse Open(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.UserAgent = "playlist-app";
            r.Timeout = r.ReadWriteTimeout = 20000;
            return (HttpWebResponse)r.GetResponse();
        }

        // The newest release if it is newer than this program, otherwise null. Blocking.
        public static Release Newer()
        {
            string json;
            using (var r = Open(Feed))
            using (var s = new StreamReader(r.GetResponseStream(), Encoding.UTF8)) json = s.ReadToEnd();
            var release = (Dictionary<string, object>)new JavaScriptSerializer { MaxJsonLength = 10000000 }.DeserializeObject(json);
            var version = new Version(((string)release["tag_name"]).TrimStart('v', 'V'));
            if (version <= Current) return null;
            var asset = ((IEnumerable)release["assets"]).Cast<Dictionary<string, object>>().FirstOrDefault(a => (string)a["name"] == SetupName);
            object digest = null;
            if (asset != null) asset.TryGetValue("digest", out digest);
            var hash = digest as string;
            var url = asset == null ? "" : (string)asset["browser_download_url"];
            if (hash == null || !hash.StartsWith("sha256:") || !url.StartsWith(Files, StringComparison.Ordinal))
                throw new InvalidDataException(L.T("The new version has no setup file that can be checked."));
            return new Release { Version = version, Url = url, Hash = hash.Substring(7), Size = Convert.ToInt64(asset["size"]) };
        }

        // Downloads the setup and returns it only if it is exactly the published file. Blocking.
        public static string Download(Release release, Action<int> progress)
        {
            if (release.Size <= 0 || release.Size > MaxBytes) throw new InvalidDataException(L.T("The downloaded file is damaged. Try again."));
            var dir = Path.Combine(Path.GetTempPath(), TempName + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, SetupName);
            try
            {
                using (var r = Open(release.Url))
                using (var from = r.GetResponseStream())
                using (var to = File.Create(file))
                using (var sha = SHA256.Create())
                {
                    var part = new byte[81920];
                    long done = 0;
                    int n, shown = -1;
                    while ((n = from.Read(part, 0, part.Length)) > 0 && (done += n) <= release.Size)
                    {
                        to.Write(part, 0, n);
                        sha.TransformBlock(part, 0, n, null, 0);
                        int percent = (int)(done * 100 / release.Size);
                        if (percent != shown) progress(shown = percent);
                    }
                    sha.TransformFinalBlock(part, 0, 0);
                    var hash = BitConverter.ToString(sha.Hash).Replace("-", "");
                    if (done != release.Size || !hash.Equals(release.Hash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException(L.T("The downloaded file is damaged. Try again."));
                }
                return file;
            }
            catch { Clean(); throw; }
        }

        // The setup waits until this program has closed, replaces it and opens it again.
        public static void Start(string setup)
        {
            Process.Start(new ProcessStartInfo(setup, Arguments(Store.AppDir)) { UseShellExecute = false, WorkingDirectory = Path.GetTempPath() }).Dispose();
        }

        internal static string Arguments(string folder)
        {
            var dir = folder.TrimEnd('\\');
            string installed;
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Playlist"))
                installed = k == null ? null : k.GetValue("InstallLocation") as string;
            // a copy that was never installed stays that way: no shortcuts, no entry in the list of apps
            bool listed = installed != null && installed.TrimEnd('\\').Equals(dir, StringComparison.OrdinalIgnoreCase);
            if (dir.EndsWith(":")) dir += "\\."; // the root of a drive
            return "/update /nodesktop" + (listed ? "" : " /noregister") + " \"/dir=" + dir + "\"";
        }

        // removes setups of earlier updates
        public static void Clean()
        {
            try
            {
                foreach (var d in Directory.GetDirectories(Path.GetTempPath(), TempName + "*"))
                    try { Directory.Delete(d, true); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
