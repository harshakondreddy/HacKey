using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows.Forms;
using HacKey.Core;

namespace HacKey
{
    /// <summary>"Check for Updates": HacKey's only network use, and only when asked.</summary>
    internal static class Updater
    {
        private static string Feed
        {
            get
            {
#if DEBUG
                // Test builds only, so the update can be exercised against local files.
                var test = Environment.GetEnvironmentVariable("HACKEY_UPDATE_FEED");
                if (!string.IsNullOrEmpty(test)) return test;
#endif
                return "https://api.github.com/repos/harshakondreddy/HacKey/releases?per_page=30";
            }
        }

        private static async Task<byte[]> Download(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            using (var client = new WebClient())
            {
                client.Headers[HttpRequestHeader.UserAgent] = "HacKey";
                var download = client.DownloadDataTaskAsync(new Uri(url));
                // A stalled connection would otherwise hold "checking for updates" until HacKey is restarted.
                if (await Task.WhenAny(download, Task.Delay(TimeSpan.FromMinutes(2))) != download)
                {
                    client.CancelAsync();
                    throw new TimeoutException("The download took too long. Check the connection and try again.");
                }
                return await download;
            }
        }

        /// <summary>Null when this is already the newest version.</summary>
        public static async Task<Releases.Release> Check()
        {
            var json = System.Text.Encoding.UTF8.GetString(await Download(Feed));
            return Releases.Pick(json, Program.Version);
        }

        /// <summary>Replaces the running exe with the release's, then relaunches it.</summary>
        /// <param name="quit">Ends the UI thread only: Application.Exit would pull the hooks' thread away too.</param>
        public static async Task Install(Releases.Release release, Action quit)
        {
            if (release.ZipUrl == null || release.SumsUrl == null) throw new InvalidOperationException("Release " + release.Tag + " has no download yet. Try again in a few minutes.");
            var data = await Download(release.ZipUrl);
            var sums = System.Text.Encoding.UTF8.GetString(await Download(release.SumsUrl));
            string digest;
            using (var sha = SHA256.Create()) digest = string.Concat(sha.ComputeHash(data).Select(b => b.ToString("x2")));
            if (!Releases.ChecksumListed(sums, digest, release.ZipName)) throw new InvalidOperationException("The download does not match its checksum.");

            var current = Application.ExecutablePath;
            var fresh = current + ".new";
            using (var zip = new ZipArchive(new MemoryStream(data)))
            {
                var entry = zip.GetEntry("HacKey.exe");
                if (entry == null) throw new InvalidOperationException("The download is not HacKey.");
                entry.ExtractToFile(fresh, true);
            }
            var old = current + ".old";
            File.Delete(old);
            // A running exe can be renamed, not overwritten.
            File.Move(current, old);
            try { File.Move(fresh, current); }
            catch { File.Move(old, current); throw; }
            // Started again the way it was started.
            var keep = Environment.GetCommandLineArgs().Skip(1).Where(a => a != "--restart" && a != "--after-update").Select(a => "\"" + a + "\"");
            Process.Start(current, string.Join(" ", keep.Concat(new[] { "--after-update" })));
            quit();
        }

        public static async void CleanUp()
        {
            // Left by an update that did not finish.
            try { File.Delete(Application.ExecutablePath + ".new"); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            var old = Application.ExecutablePath + ".old";
            // Right after an update the old copy may still be on its way out.
            for (int attempt = 0; attempt < 10 && File.Exists(old); attempt++)
            {
                try { File.Delete(old); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                await Task.Delay(500);
            }
        }
    }
}
