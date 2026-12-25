using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OnTopReplica.Native;

namespace OnTopReplica.TvMode {

    partial class RemoteForm {

        #region TV casting

        private void StartCasting(WindowHandle window) {
            var display = SelectedDisplay;
            if (display == null || Screen.AllScreens.Length < 2) {
                PinError(Strings.TvModeErrorOneScreen);
                return;
            }

            var audioId = AudioIdOf(_audio);

            RememberSetupSize();
            ShowCastingView(window, display);

            var session = new TvSession(window, display, this, _mirror);
            try {
                session.Start(audioId);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to start the TV session", ex);
                session.Dispose();
                ShowSetupView();
                PinError(Strings.TvModeErrorStart + " " + ex.Message);
                return;
            }

            _session = session;
            _session.Ended += Session_Ended;
            _session.AudioFailed += (s, e) => ShowCastAudioError();
            if (TabAudioBridge.Instance != null)
                TabAudioBridge.Instance.Changed += TabAudio_Changed;
            SelectAudio(_castAudio, audioId);
            ShowCastAudioError();
            TopMost = _onTop.Checked;
            ApplySavedOpacity();
            CastingChanged?.Invoke(this, EventArgs.Empty);
            _ = StartTabAudioAsync();
        }

        /// <summary>Stops casting to the TV and goes back to the setup view, optionally explaining why.</summary>
        public void StopCasting(string reason) {
            StopCasting(reason, false);
        }

        private void StopCasting(string reason, bool showRemote) {
            if (_session == null)
                return;

            var session = _session;
            _session = null;
            CancelTabAudioStart();
            _castWindowTitle = null;
            session.Ended -= Session_Ended;
            if (TabAudioBridge.Instance != null)
                TabAudioBridge.Instance.Changed -= TabAudio_Changed;
            session.Dispose();

            ShowSetupView();
            PinError(reason);
            ReloadLists();
            CastingChanged?.Invoke(this, EventArgs.Empty);
            if (showRemote)
                ShowRemote(!session.ShouldFocusWindow);
            session.FocusRestoredWindow();
        }

        private void Session_Ended(object sender, EventArgs e) {
            StopCasting(Strings.TvModeEnded, true);
        }

        private void ShowCastAudioError() {
            if (_session == null)
                return;

            _castHint.Text = _session.AudioError != null
                ? Strings.TvModeErrorAudio + " " + _session.AudioError
                : TabAudioHint() ?? Strings.TvModeMirrorHint;
            if (_session.AudioError != null)
                SelectAudio(_castAudio, null);
        }

        /// <summary>Hint about the browser extension's tab audio, when relevant to the cast window.</summary>
        private string TabAudioHint() {
            if (!_session.UsesTabAudio)
                return null;

            if (_tabAudioStart != null)
                return Strings.TabAudioStarting;
            var bridge = TabAudioBridge.Instance;
            var path = _session.TabAudioBrowserPath;
            var status = bridge?.StatusOf(path);
            if (status?.Capturing == true)
                return string.Format(Strings.TabAudioActive, status.CaptureTitle ?? "");
            if (TabAudioReady(status))
                return Strings.TabAudioNoResponse;
            //Set up earlier in this run but gone now: the browser stopped the extension's background
            if (status == null && bridge?.KnownShortcutOf(path) != null)
                return Strings.TabAudioDisconnected;
            return Strings.TabAudioNeedsSetup;
        }

        private static bool TabAudioReady(TabAudioBridge.BrowserStatus status) =>
            status?.DevicesVisible == true && TabAudioBrowsers.ParseShortcut(status.Shortcut) != null;

        /// <summary>
        /// Shortcut to press in the browser to start sending the cast tab's audio, or null when it cannot
        /// be started from WindowRelay.
        /// </summary>
        /// <param name="status">Status of the connected extension, or null when it is not connected.</param>
        /// <param name="knownShortcut">Shortcut the extension reported earlier in this run, if any.</param>
        internal static string CaptureShortcut(TabAudioBridge.BrowserStatus status, string knownShortcut) {
            if (status != null) {
                //The extension checks the actual output before capturing. Its permission status is only a setup hint.
                return status.Capturing || TabAudioBrowsers.ParseShortcut(status.Shortcut) == null ? null : status.Shortcut;
            }
            //The keyboard command also wakes up an idle extension, which then reconnects and starts
            return TabAudioBrowsers.ParseShortcut(knownShortcut) != null ? knownShortcut : null;
        }

        CancellationTokenSource _tabAudioStart;

        private void CancelTabAudioStart() {
            var attempt = _tabAudioStart;
            _tabAudioStart = null;
            attempt?.Cancel();
        }

        private async Task StartTabAudioAsync() {
            var session = _session;
            var bridge = TabAudioBridge.Instance;
            if (session?.UsesTabAudio != true || bridge == null || _tabAudioStart != null)
                return;

            using var attempt = new CancellationTokenSource();
            _tabAudioStart = attempt;
            var token = attempt.Token;
            var path = session.TabAudioBrowserPath;
            var window = session.Window.Handle;
            bool attemptedShortcut = false;
            try {
                ShowCastAudioError();
                bridge.RequestStatus();
                var status = bridge.StatusOf(path);
                if (status?.Capturing == true)
                    bridge.StopCapture(path);
                for (int i = 0; i < 10 && (status?.Capturing == true || CaptureShortcut(status, bridge.KnownShortcutOf(path)) == null); i++) {
                    await Task.Delay(100, token);
                    status = bridge.StatusOf(path);
                }
                var shortcut = CaptureShortcut(status, bridge.KnownShortcutOf(path));
                if (shortcut == null)
                    return;

                //Chromium requires a user gesture in the target browser to start tab capture.
                //A disconnected extension first has to start its native host, which takes longer.
                attemptedShortcut = true;
                int waitSteps = status == null ? 80 : 30;
                bool pressed = await TabAudioBrowsers.PressShortcut(window, shortcut, token);
                for (int i = 0; pressed && i < waitSteps && bridge.StatusOf(path)?.Capturing != true; i++)
                    await Task.Delay(100, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) {
            }
            catch (Exception ex) {
                Log.WriteException("Unable to start browser tab audio", ex);
            }
            finally {
                if (_tabAudioStart == attempt) {
                    _tabAudioStart = null;
                    if (attemptedShortcut && Visible && WindowManagerMethods.GetForegroundWindow() == window)
                        Activate();
                    ShowCastAudioError();
                }
            }
        }

        private void TabAudio_Changed(object sender, EventArgs e) {
            ShowCastAudioError();
        }

        private void ShowCastingView(WindowHandle window, Screen tv) {
            SuspendLayout();
            _castWindowTitle = window.Title;
            _castTitle.Text = string.Format(Strings.TvModeCasting, window.Title);
            _castHint.Text = Strings.TvModeMirrorHint;
            SetChromeless(false);
            _castAudio.Visible = true;
            _thumb.Visible = false;
            _mirror.Visible = true;
            _onTop.Checked = true;
            _setup.Visible = false;
            _casting.Visible = true;
            MinimumSize = new Size(LogicalToDeviceUnits(480), LogicalToDeviceUnits(300));
            ResumeLayout(true);

            //Mirror sized to the TV's aspect ratio, on the screen hosting the remote (never the TV)
            var home = Screen.AllScreens.FirstOrDefault(s => s.DeviceName != tv.DeviceName && s.Bounds.Contains(Bounds.Location))
                ?? Screen.AllScreens.FirstOrDefault(s => s.Primary && s.DeviceName != tv.DeviceName)
                ?? Screen.AllScreens.First(s => s.DeviceName != tv.DeviceName);
            var area = home.WorkingArea;
            int chrome = Height - ClientSize.Height;
            int extraHeight = _toolbar.Height + _castHint.Height;
            int width = Math.Min(LogicalToDeviceUnits(760), area.Width * 2 / 3);
            int height = width * tv.Bounds.Height / Math.Max(1, tv.Bounds.Width) + extraHeight + chrome;
            if (height > area.Height * 3 / 4) {
                height = area.Height * 3 / 4;
                width = (height - extraHeight - chrome) * tv.Bounds.Width / Math.Max(1, tv.Bounds.Height) + (Width - ClientSize.Width);
            }
            Bounds = new Rectangle(area.Right - width - LogicalToDeviceUnits(24), area.Bottom - height - LogicalToDeviceUnits(24), width, height);
        }

        #endregion

    }

}
