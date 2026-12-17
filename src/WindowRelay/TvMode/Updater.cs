using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace OnTopReplica.TvMode {

    /// <summary>A newer release published on GitHub.</summary>
    sealed class UpdateInfo {
        public Version Version;
        public string Tag;
        public string PageUrl;
        public string PackageUrl;
        public string PackageSha256;
        public string Notes;
    }

    /// <summary>
    /// Checks GitHub Releases for a newer version and installs it in place. A running exe can be
    /// renamed but not overwritten, so each update gets its own backups. The new version waits for
    /// the exiting process and retries cleanup on later launches if a backup is still in use.
    /// </summary>
    static class Updater {

        const string LatestReleaseApi = "https://api.github.com/repos/sinmentis/WindowRelay/releases/latest";
        const string PackageSuffix = "_portable.zip";
        const string ExeName = "WindowRelay.exe";
        const string OldSuffix = ".old";
        const string CleanupListName = "WindowRelay.update-cleanup";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WindowRelay";

        /// <summary>Command-line switch, followed by the old process ID, passed to the updated exe.</summary>
        public const string UpdatedArgument = "--updated";

        static readonly HttpClient Http = CreateClient();

        public static Version CurrentVersion {
            get { return Normalize(typeof(Updater).Assembly.GetName().Version); }
        }

        static string InstallDirectory {
            get { return AppContext.BaseDirectory; }
        }

        static HttpClient CreateClient() {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("WindowRelay/" + CurrentVersion);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        /// <summary>Returns the latest release if it is newer than this build, otherwise null.</summary>
        public static async Task<UpdateInfo> CheckAsync(CancellationToken cancel = default) {
            using (var response = await Http.GetAsync(LatestReleaseApi, cancel).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                using (var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
                using (var json = await JsonDocument.ParseAsync(stream, default, cancel).ConfigureAwait(false)) {
                    var info = ParseRelease(json.RootElement);
                    return info != null && info.Version > CurrentVersion ? info : null;
                }
            }
        }

        static UpdateInfo ParseRelease(JsonElement release) {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean())
                return null;
            if (release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean())
                return null;

            string tag = release.GetProperty("tag_name").GetString();
            var version = ParseTag(tag);
            if (version == null)
                return null;

            var info = new UpdateInfo {
                Version = version,
                Tag = tag,
                PageUrl = release.GetProperty("html_url").GetString(),
                Notes = release.TryGetProperty("body", out var body) ? body.GetString() : null
            };
            foreach (var asset in release.GetProperty("assets").EnumerateArray()) {
                string name = asset.GetProperty("name").GetString();
                if (name == null || !name.EndsWith(PackageSuffix, StringComparison.OrdinalIgnoreCase))
                    continue;
                info.PackageUrl = asset.GetProperty("browser_download_url").GetString();
                if (asset.TryGetProperty("digest", out var digest) && digest.ValueKind == JsonValueKind.String) {
                    string value = digest.GetString();
                    if (value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        info.PackageSha256 = value.Substring(7);
                }
                break;
            }
            return info;
        }

        /// <summary>Parses tags such as "v2", "v2.1.0" or "2.1".</summary>
        public static Version ParseTag(string tag) {
            if (string.IsNullOrWhiteSpace(tag))
                return null;
            string text = tag.Trim().TrimStart('v', 'V');
            if (!text.Contains('.'))
                text += ".0";
            return Version.TryParse(text, out var version) ? Normalize(version) : null;
        }

        static Version Normalize(Version v) {
            return new Version(v.Major, Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }

        /// <summary>True when this copy's folder can be written (e.g. not under Program Files).</summary>
        public static bool CanInstallInPlace() {
            try {
                string probe = Path.Combine(InstallDirectory, ".update-probe");
                File.WriteAllText(probe, string.Empty);
                File.Delete(probe);
                return true;
            }
            catch (Exception) {
                return false;
            }
        }

        /// <summary>
        /// Downloads and verifies the update, swaps it into place and starts it. The caller must
        /// exit the application right after this returns.
        /// </summary>
        public static async Task InstallAsync(UpdateInfo update, IProgress<int> progress, CancellationToken cancel) {
            if (update.PackageUrl == null)
                throw new InvalidOperationException("The release has no portable package.");

            string work = Path.Combine(Path.GetTempPath(), "WindowRelay-update");
            if (Directory.Exists(work))
                Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            string package = Path.Combine(work, "package.zip");
            string staging = Path.Combine(work, "files");

            await DownloadAsync(update.PackageUrl, package, progress, cancel).ConfigureAwait(false);
            if (update.PackageSha256 != null)
                VerifySha256(package, update.PackageSha256);

            ZipFile.ExtractToDirectory(package, staging);
            if (!File.Exists(Path.Combine(staging, ExeName)))
                throw new InvalidDataException("The update package does not contain " + ExeName + ".");
            var newVersion = FileVersionInfo.GetVersionInfo(Path.Combine(staging, ExeName));
            Log.Write("Update package {0} verified (file version {1})", update.Tag, newVersion.FileVersion);

            cancel.ThrowIfCancellationRequested();
            SwapFiles(staging, InstallDirectory);
            RecordInstalledVersion(update.Version);

            Process.Start(new ProcessStartInfo {
                FileName = Path.Combine(InstallDirectory, ExeName),
                Arguments = UpdatedArgument + " " + Environment.ProcessId,
                WorkingDirectory = InstallDirectory,
                UseShellExecute = false
            });
        }

        static async Task DownloadAsync(string url, string path, IProgress<int> progress, CancellationToken cancel) {
            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false)) {
                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;
                using (var source = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
                using (var target = File.Create(path)) {
                    var buffer = new byte[81920];
                    long done = 0;
                    int read, last = -1;
                    while ((read = await source.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0) {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                        done += read;
                        if (total > 0) {
                            int percent = (int)(done * 100 / total.Value);
                            if (percent != last)
                                progress?.Report(last = percent);
                        }
                    }
                }
            }
        }

        static void VerifySha256(string path, string expected) {
            using (var stream = File.OpenRead(path)) {
                string actual = Convert.ToHexString(SHA256.HashData(stream));
                if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The downloaded update is corrupted (checksum mismatch).");
            }
        }

        /// <summary>Moves each existing file aside and copies the new one in; rolls back on failure.</summary>
        internal static void SwapFiles(string staging, string target) {
            string list = Path.Combine(target, CleanupListName);
            string backupSuffix = "." + Guid.NewGuid().ToString("N") + OldSuffix;
            string nextList = list + backupSuffix + ".tmp";
            var pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(list))
                pending.UnionWith(File.ReadAllLines(list));

            var moved = new List<(string Destination, string Backup)>();
            var added = new List<string>();
            try {
                foreach (var source in Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories)) {
                    string relative = Path.GetRelativePath(staging, source);
                    string destination = Path.Combine(target, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));

                    if (File.Exists(destination)) {
                        // A browser helper can keep a previous backup mapped after the desktop app exits.
                        string legacyBackup = destination + OldSuffix;
                        if (File.Exists(legacyBackup))
                            pending.Add(legacyBackup);
                        string backup = destination + backupSuffix;
                        File.Move(destination, backup);
                        moved.Add((destination, backup));
                        pending.Add(backup);
                    }
                    else {
                        added.Add(destination);
                    }
                    File.Copy(source, destination);
                }
                File.WriteAllLines(nextList, pending);
                File.Move(nextList, list, overwrite: true);
            }
            catch (Exception) {
                foreach (var path in added)
                    TryDelete(path);
                foreach (var (destination, backup) in moved) {
                    try {
                        if (File.Exists(destination))
                            File.Delete(destination);
                        File.Move(backup, destination);
                    }
                    catch (Exception ex) {
                        Log.WriteException("Unable to roll back " + destination, ex);
                    }
                }
                throw;
            }
            finally {
                if (File.Exists(nextList))
                    TryDelete(nextList);
            }
        }

        /// <summary>Keeps "Apps &amp; features" in sync when this is the installed copy.</summary>
        static void RecordInstalledVersion(Version version) {
            try {
                using (var key = Registry.CurrentUser.OpenSubKey(UninstallKey, true)) {
                    if (key == null)
                        return;
                    string location = (key.GetValue("InstallLocation") as string ?? string.Empty).Trim('"').TrimEnd('\\');
                    if (!string.Equals(location, InstallDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        return;
                    key.SetValue("DisplayVersion", version.ToString(3));
                }
            }
            catch (Exception ex) {
                Log.WriteException("Unable to update the installed version", ex);
            }
        }

        /// <summary>
        /// Called at startup. When launched by an update, waits for the previous process to exit;
        /// then removes files left over from the swap.
        /// </summary>
        public static void FinishPendingUpdate(string[] args) {
            int index = Array.IndexOf(args, UpdatedArgument);
            if (index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int pid)) {
                try {
                    using (var previous = Process.GetProcessById(pid))
                        previous.WaitForExit(20000);
                }
                catch (ArgumentException) {
                    //Already gone
                }
                Log.Write("Updated to v.{0}", CurrentVersion);
            }

            try {
                CleanupBackups(InstallDirectory);
                string work = Path.Combine(Path.GetTempPath(), "WindowRelay-update");
                if (Directory.Exists(work))
                    Directory.Delete(work, true);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to clean up after update", ex);
            }
        }

        internal static void CleanupBackups(string target) {
            string list = Path.Combine(target, CleanupListName);
            if (!File.Exists(list))
                return;

            bool clean = true;
            foreach (var old in File.ReadAllLines(list)) {
                if (old.EndsWith(OldSuffix, StringComparison.OrdinalIgnoreCase) && File.Exists(old))
                    clean &= TryDelete(old);
            }
            if (clean)
                TryDelete(list);
        }

        static bool TryDelete(string path) {
            try {
                File.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                Log.Write("Unable to delete update file {0}: {1}", path, ex.Message);
                return false;
            }
        }

    }

}
