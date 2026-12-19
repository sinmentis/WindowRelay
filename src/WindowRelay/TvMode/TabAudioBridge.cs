using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// App side of the browser extension link: accepts the native messaging hosts (one per
    /// browser profile) on a named pipe, tells them about the TV session and tracks which
    /// browsers currently send a tab's audio to the TV themselves.
    /// </summary>
    sealed class TabAudioBridge {

        sealed class Client {
            public StreamWriter Writer;
            public readonly SemaphoreSlim WriteLock = new SemaphoreSlim(1, 1);
            public string Browser;
            public bool Capturing;
            public string Title;
            public string Shortcut;
            public string Devices;
            public string ExtensionId;
        }

        /// <summary>What the extension of one browser reported.</summary>
        public sealed class BrowserStatus {
            /// <summary>Keyboard shortcut that toggles the capture of the active tab, or empty when none is set.</summary>
            public string Shortcut { get; init; }
            /// <summary>Whether the browser shows audio output names to the extension.</summary>
            public bool DevicesVisible { get; init; }
            /// <summary>Whether the extension reported its status yet.</summary>
            public bool Known { get; init; }
            public bool Capturing { get; init; }
            public string CaptureTitle { get; init; }
            /// <summary>ID of the connected extension (store or manually loaded), or null if not reported yet.</summary>
            public string ExtensionId { get; init; }
        }

        static TabAudioBridge _instance;

        readonly SynchronizationContext _ui;
        readonly List<Client> _clients = new List<Client>();
        //Browser executable -> last shortcut its extension reported, kept after it disconnects
        readonly Dictionary<string, string> _knownShortcuts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly CancellationTokenSource _stop = new CancellationTokenSource();
        bool _sessionActive;
        string _deviceName;
        string _browserPath;

        TabAudioBridge(SynchronizationContext ui) {
            _ui = ui;
        }

        /// <summary>The running bridge, or null before <see cref="Start"/>.</summary>
        public static TabAudioBridge Instance {
            get { return _instance; }
        }

        /// <summary>Starts listening. Must be called on the UI thread; events are raised on it.</summary>
        public static void Start() {
            if (_instance != null)
                return;
            var ui = SynchronizationContext.Current ?? throw new InvalidOperationException("No UI synchronization context");
            _instance = new TabAudioBridge(ui);
            Task.Run(_instance.AcceptLoop);
        }

        public static void Shutdown() {
            _instance?._stop.Cancel();
            _instance = null;
        }

        /// <summary>Raised on the UI thread when a browser connects, disconnects or starts/stops a tab capture.</summary>
        public event EventHandler Changed;

        /// <summary>Gets whether any browser extension is connected.</summary>
        public bool AnyConnected {
            get { return _clients.Count > 0; }
        }

        /// <summary>Gets whether an extension of the browser with this executable is connected.</summary>
        public bool IsConnected(string browserPath) {
            return browserPath != null && _clients.Any(c => SamePath(c.Browser, browserPath));
        }

        /// <summary>Executables of the browsers currently sending a tab's audio to the TV.</summary>
        public IReadOnlyCollection<string> CapturingBrowsers {
            get {
                return _clients.Where(c => c.Capturing && c.Browser != null)
                    .Select(c => c.Browser)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        /// <summary>Status of the extension in the browser with this executable, or null when it is not connected.</summary>
        public BrowserStatus StatusOf(string browserPath) {
            var clients = _clients.Where(c => browserPath != null && SamePath(c.Browser, browserPath)).ToList();
            if (clients.Count == 0)
                return null;
            //Several profiles may be connected: prefer the most complete one
            var best = clients.OrderByDescending(c => c.Capturing)
                .ThenByDescending(c => c.Devices == "granted")
                .ThenByDescending(c => !string.IsNullOrEmpty(c.Shortcut))
                .First();
            return new BrowserStatus {
                Shortcut = best.Shortcut ?? "",
                DevicesVisible = best.Devices == "granted",
                Known = best.Devices != null,
                Capturing = best.Capturing,
                CaptureTitle = best.Title,
                ExtensionId = best.ExtensionId,
            };
        }

        /// <summary>
        /// Last shortcut the extension of this browser reported during this run, kept after it disconnects
        /// (empty when it reported none); null when it never connected.
        /// </summary>
        public string KnownShortcutOf(string browserPath) {
            return browserPath != null && _knownShortcuts.TryGetValue(browserPath, out var shortcut) ? shortcut : null;
        }

        /// <summary>Asks every extension to report its status again (e.g. after the user changed a setting).</summary>
        public void RequestStatus() {
            var message = new JsonObject { ["type"] = "query" }.ToJsonString();
            foreach (var client in _clients.ToList())
                _ = SendAsync(client, message);
        }

        /// <summary>Stops a previous capture before starting audio on the newly cast window.</summary>
        public void StopCapture(string browserPath) {
            var message = new JsonObject { ["type"] = "stop" }.ToJsonString();
            foreach (var client in _clients.Where(c => c.Capturing && SamePath(c.Browser, browserPath)).ToList())
                _ = SendAsync(client, message);
        }

        /// <summary>Tells every extension whether WindowRelay is casting and which audio output the TV uses.</summary>
        public void PublishSession(bool active, string deviceName, string browserPath) {
            if (_sessionActive == active && _deviceName == deviceName && SamePath(_browserPath, browserPath))
                return;
            _sessionActive = active;
            _deviceName = active ? deviceName : null;
            _browserPath = browserPath;
            foreach (var client in _clients.ToList())
                _ = SendAsync(client, SessionMessage(client));
        }

        string SessionMessage(Client client) {
            return new JsonObject {
                ["type"] = "session",
                ["active"] = _sessionActive,
                ["deviceName"] = _browserPath == null || SamePath(client.Browser, _browserPath) ? _deviceName : null,
            }.ToJsonString();
        }

        static bool SamePath(string a, string b) {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        async Task AcceptLoop() {
            var name = TabAudioHost.PipeName;
            while (!_stop.IsCancellationRequested) {
                NamedPipeServerStream pipe;
                try {
                    pipe = new NamedPipeServerStream(name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                }
                catch (Exception ex) {
                    Log.WriteException("Unable to open the browser extension pipe", ex);
                    return;
                }

                try {
                    await pipe.WaitForConnectionAsync(_stop.Token);
                }
                catch (Exception) {
                    pipe.Dispose();
                    continue;
                }
                _ = Task.Run(() => Serve(pipe));
            }
        }

        async Task Serve(NamedPipeServerStream pipe) {
            var client = new Client { Writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" } };
            using (pipe) {
                try {
                    var reader = new StreamReader(pipe, new UTF8Encoding(false));
                    string line;
                    while ((line = await reader.ReadLineAsync(_stop.Token)) != null) {
                        var text = line;
                        _ui.Post(_ => Handle(client, text), null);
                    }
                }
                catch (Exception) {
                }
            }
            _ui.Post(_ => Remove(client), null);
        }

        void Handle(Client client, string line) {
            JsonNode message;
            try {
                message = JsonNode.Parse(line);
            }
            catch (JsonException) {
                return;
            }

            switch ((string)message?["type"]) {
                case "hello":
                    client.Browser = (string)message["browser"];
                    _clients.Add(client);
                    if (client.Browser != null)
                        _knownShortcuts.TryAdd(client.Browser, "");
                    Log.Write("Browser extension connected ({0})", client.Browser ?? "unknown browser");
                    _ = SendAsync(client, SessionMessage(client));
                    break;

                case "capture":
                    if (!_clients.Contains(client))
                        return;
                    client.Capturing = (bool?)message["active"] ?? false;
                    client.Title = client.Capturing ? (string)message["title"] : null;
                    Log.Write("Tab audio capture {0} in {1}", client.Capturing ? "started" : "stopped", client.Browser);
                    break;

                case "status":
                    if (!_clients.Contains(client))
                        return;
                    var shortcut = (string)message["shortcut"];
                    var devices = (string)message["devices"];
                    client.ExtensionId = (string)message["id"] ?? client.ExtensionId;
                    if (client.Browser != null && !string.IsNullOrEmpty(shortcut))
                        _knownShortcuts[client.Browser] = shortcut;
                    if (shortcut == client.Shortcut && devices == client.Devices)
                        return;
                    client.Shortcut = shortcut;
                    client.Devices = devices;
                    Log.Write("Browser extension status in {0}: shortcut '{1}', audio output names {2}", client.Browser, shortcut, devices);
                    break;

                default:
                    return;
            }
            Changed?.Invoke(this, EventArgs.Empty);
        }

        void Remove(Client client) {
            if (!_clients.Remove(client))
                return;
            Log.Write("Browser extension disconnected ({0})", client.Browser);
            Changed?.Invoke(this, EventArgs.Empty);
        }

        static async Task SendAsync(Client client, string line) {
            await client.WriteLock.WaitAsync();
            try {
                await client.Writer.WriteLineAsync(line);
            }
            catch (Exception) {
                //The reading side notices the disconnection
            }
            finally {
                client.WriteLock.Release();
            }
        }

    }

}
