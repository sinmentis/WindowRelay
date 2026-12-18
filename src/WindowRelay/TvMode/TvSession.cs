using System;
using System.Collections.Generic;
using Microsoft.Win32;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OnTopReplica.Native;
using OnTopReplica.Properties;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// One "cast to TV" session: the window placed borderless on the TV, its audio routed to the TV,
    /// the real cursor kept off the TV (except while driving it through the mirror) and everything
    /// restored on <see cref="Stop"/>.
    /// </summary>
    sealed class TvSession : IDisposable {

        const int TickInterval = 250;
        const int AudioSyncTicks = 4;

        readonly Form _remote;
        readonly TvMirror _mirror;
        readonly Timer _timer = new Timer { Interval = TickInterval };
        readonly WindowTvSource _source;
        readonly VirtualMouse _mouse;

        AudioRouter _audio;
        int _ticks;
        bool _active;
        bool _focusAfterStop;

        public TvSession(WindowHandle window, Screen tvScreen, Form remote, TvMirror mirror) {
            _source = new WindowTvSource(window, tvScreen);
            var path = TvModeMethods.GetProcessImagePath(TvModeMethods.GetWindowProcessId(window.Handle));
            TabAudioBrowserPath = TabAudioBrowsers.FromPath(path)?.Path;
            _remote = remote ?? throw new ArgumentNullException(nameof(remote));
            _mirror = mirror ?? throw new ArgumentNullException(nameof(mirror));
            _mouse = new VirtualMouse(mirror);
            _mouse.Entering += (s, e) => TvModeMethods.ReleaseCursorClip();
            _mouse.Exited += (s, e) => ClipCursorOffTv();
            _timer.Tick += Timer_Tick;
            SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            if (TabAudioBridge.Instance != null)
                TabAudioBridge.Instance.Changed += TabAudio_Changed;
        }

        /// <summary>Raised when the session ends by itself (window closed, TV disconnected, error).</summary>
        public event EventHandler Ended;

        /// <summary>Raised when the audio routing fails and is abandoned.</summary>
        public event EventHandler AudioFailed;

        public WindowHandle Window {
            get { return _source.Window; }
        }

        public Screen TvScreen {
            get { return _source.TvScreen; }
        }

        public string AudioDeviceId { get; private set; }

        public string TabAudioBrowserPath { get; }

        public bool UsesTabAudio => TabAudioBrowserPath != null && !string.IsNullOrEmpty(AudioDeviceId);

        public string AudioError { get; private set; }

        public bool IsActive {
            get { return _active; }
        }

        public bool ShouldFocusWindow {
            get { return _focusAfterStop && _source.IsAlive; }
        }

        public void Start(string audioDeviceId) {
            if (_active)
                return;

            _source.PlaceOnTv();
            _active = true;

            try {
                KeepRemoteOffTv();
                _mirror.TvScreen = _source.TvScreen;
                SetAudioDevice(audioDeviceId);
                ClipCursorOffTv();
                _mouse.Start();
                _timer.Start();
            }
            catch {
                Stop();
                throw;
            }

            Log.Write("TV session started on {0}", _source.TvScreen.DeviceName);
        }

        /// <summary>Changes the TV audio device (null leaves audio untouched).</summary>
        public void SetAudioDevice(string deviceId) {
            if (_audio != null) {
                _audio.RestoreAll();
                _audio = null;
            }

            AudioDeviceId = deviceId;
            AudioError = null;
            //Never move other tabs to the TV, even while the extension is unavailable.
            if (!string.IsNullOrEmpty(deviceId) && _active && !UsesTabAudio) {
                _audio = new AudioRouter(deviceId);
                SyncAudio();
            }
            PublishTabAudioSession();
        }

        /// <summary>Tells the browser extensions the TV's audio output, so a captured tab plays there.</summary>
        private void PublishTabAudioSession() {
            var bridge = TabAudioBridge.Instance;
            if (bridge == null)
                return;

            string deviceName = null;
            if (_active && !string.IsNullOrEmpty(AudioDeviceId)) {
                try {
                    deviceName = AudioInterop.GetRenderEndpoints().FirstOrDefault(d => d.Id == AudioDeviceId)?.Name;
                }
                catch (Exception ex) {
                    Log.WriteException("Unable to resolve the TV audio device name", ex);
                }
            }
            bridge.PublishSession(_active, deviceName, TabAudioBrowserPath);
        }

        private void TabAudio_Changed(object sender, EventArgs e) {
            if (_active)
                SyncAudio();
        }

        public void Stop() {
            if (!_active)
                return;
            _active = false;

            _timer.Stop();
            _mouse.Stop();
            TvModeMethods.ReleaseCursorClip();
            _mirror.TvScreen = null;

            if (_audio != null) {
                try {
                    _audio.RestoreAll();
                }
                catch (Exception ex) {
                    Log.WriteException("Unable to restore TV audio routing", ex);
                }
                _audio = null;
            }

            PublishTabAudioSession();

            try {
                var returnScreen = Settings.Default.ReturnWindowOnStop ? RemoteScreen() : null;
                _focusAfterStop = _source.RestorePlacement(returnScreen) && returnScreen != null;
            }
            catch (Exception ex) {
                Log.WriteException("Unable to restore the TV window", ex);
            }

            Log.Write("TV session stopped");
        }

        public void FocusRestoredWindow() {
            if (!ShouldFocusWindow)
                return;
            _focusAfterStop = false;

            var hwnd = Window.Handle;
            if (WindowManagerMethods.GetForegroundWindow() == hwnd || WindowManagerMethods.SetForegroundWindow(hwnd))
                return;

            Log.Write("Unable to bring the restored TV window to the foreground");
            if (!TvModeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                TvModeMethods.SWP_NOSIZE | TvModeMethods.SWP_NOMOVE | TvModeMethods.SWP_SHOWWINDOW))
                Log.Write("Unable to bring the restored TV window to the top (Win32 error {0})", System.Runtime.InteropServices.Marshal.GetLastPInvokeError());
        }

        private Screen RemoteScreen() {
            var bounds = _remote.WindowState == FormWindowState.Minimized ? _remote.RestoreBounds : _remote.Bounds;
            if (!bounds.IsEmpty && Screen.AllScreens.Any(s => s.Bounds.IntersectsWith(bounds)))
                return Screen.FromRectangle(bounds);
            if (bounds.IsEmpty && _remote.IsHandleCreated)
                return Screen.FromControl(_remote);
            return Screen.PrimaryScreen ?? Screen.AllScreens.FirstOrDefault();
        }

        private void Timer_Tick(object sender, EventArgs e) {
            if (!_active)
                return;

            if (!_source.IsAlive) {
                End();
                return;
            }

            _source.KeepOnTv();
            _mouse.Validate();

            //Other applications (and some system events) reset the clip rectangle
            if (!_mouse.IsInside)
                ClipCursorOffTv();

            if (++_ticks % AudioSyncTicks == 0)
                SyncAudio();
        }

        private void SystemEvents_DisplaySettingsChanged(object sender, EventArgs e) {
            //Raised on the UI thread (the thread that subscribed)
            if (_active && !Screen.AllScreens.Any(_source.IsTvScreen))
                End();
        }

        private void End() {
            Stop();
            Ended?.Invoke(this, EventArgs.Empty);
        }

        private void SyncAudio() {
            if (_audio == null)
                return;

            try {
                _audio.Sync(ExcludeTabAudioBrowsers(_source.GetAudioProcessIds()));
            }
            catch (Exception ex) {
                Log.WriteException("TV audio routing failed", ex);
                AudioError = ex.Message;
                _audio.RestoreAll();
                _audio = null;
                AudioFailed?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>
        /// Leaves out browsers whose extension sends a single tab's audio to the TV: the rest of
        /// that browser keeps playing locally (the router restores it).
        /// </summary>
        private static IEnumerable<int> ExcludeTabAudioBrowsers(IEnumerable<int> pids) {
            var browsers = TabAudioBridge.Instance?.CapturingBrowsers;
            if (browsers == null || browsers.Count == 0)
                return pids;

            var excluded = new HashSet<string>(browsers, StringComparer.OrdinalIgnoreCase);
            return pids.Where(pid => {
                var path = TvModeMethods.GetProcessImagePath(pid);
                return path == null || !excluded.Contains(path);
            }).ToList();
        }

        /// <summary>Moves the remote to a non-TV screen if it is on the TV.</summary>
        private void KeepRemoteOffTv() {
            if (!_source.IsTvScreen(Screen.FromControl(_remote)))
                return;

            var target = Screen.AllScreens.FirstOrDefault(s => s.Primary && !_source.IsTvScreen(s))
                ?? Screen.AllScreens.FirstOrDefault(s => !_source.IsTvScreen(s));
            if (target == null)
                return;

            if (_remote.WindowState != FormWindowState.Normal)
                _remote.WindowState = FormWindowState.Normal;

            var area = target.WorkingArea;
            var size = new Size(Math.Min(_remote.Width, area.Width), Math.Min(_remote.Height, area.Height));
            _remote.Bounds = new Rectangle(
                area.Left + (area.Width - size.Width) / 2,
                area.Top + (area.Height - size.Height) / 2,
                size.Width, size.Height);
        }

        private void ClipCursorOffTv() {
            if (!_active)
                return;

            var clip = GetCursorArea();
            if (clip.IsEmpty)
                return;

            var rect = new NRectangle(clip);
            TvModeMethods.ClipCursor(ref rect);
        }

        /// <summary>
        /// Gets the rectangle the cursor is confined to: all non-TV screens if their bounding box
        /// does not overlap the TV, otherwise the single non-TV screen in use.
        /// </summary>
        private Rectangle GetCursorArea() {
            var tv = _source.TvScreen.Bounds;
            var others = Screen.AllScreens.Where(s => !_source.IsTvScreen(s)).ToList();
            if (others.Count == 0)
                return Rectangle.Empty;

            var union = others.Select(s => s.Bounds).Aggregate(Rectangle.Union);
            if (!union.IntersectsWith(tv))
                return union;

            var cursorScreen = others.FirstOrDefault(s => s.Bounds.Contains(Cursor.Position));
            return (cursorScreen ?? others.OrderByDescending(s => s.Bounds.Width * s.Bounds.Height).First()).Bounds;
        }

        public void Dispose() {
            SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
            if (TabAudioBridge.Instance != null)
                TabAudioBridge.Instance.Changed -= TabAudio_Changed;
            Stop();
            _timer.Dispose();
            _mouse.Dispose();
        }

    }

}
