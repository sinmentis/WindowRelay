using System;
using System.Windows.Forms;
using OnTopReplica.Properties;
using OnTopReplica.Theming;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// Tray application: owns the app's single window (the remote) and the tray icon.
    /// </summary>
    sealed class TrayApp : ApplicationContext {

        readonly NotifyIcon _icon;
        readonly ContextMenuStrip _menu;
        readonly ToolStripMenuItem _stopItem;
        readonly ToolStripMenuItem _openItem;
        readonly ToolStripMenuItem _updateItem;
        readonly ToolStripMenuItem _tabAudioItem;
        readonly ToolStripMenuItem _settingsItem;
        readonly ToolStripMenuItem _aboutItem;
        readonly ToolStripMenuItem _exitItem;
        readonly RemoteForm _remote;
        readonly Timer _updateTimer;

        bool _exiting;
        UpdateInfo _pendingUpdate;
        Version _announcedVersion;

        public TrayApp(bool showRemote = true) {
            _remote = new RemoteForm();
            //After the first control: the UI synchronization context exists
            TabAudioBridge.Start();
            _remote.ExitRequested += (s, e) => Exit();
            _remote.CastingChanged += (s, e) => UpdateMenu();

            _openItem = new ToolStripMenuItem(null, null, (s, e) => _remote.ShowRemote()) {
                Font = new System.Drawing.Font(System.Drawing.SystemFonts.MenuFont, System.Drawing.FontStyle.Bold)
            };
            _stopItem = new ToolStripMenuItem(null, null, (s, e) => _remote.Stop());
            _updateItem = new ToolStripMenuItem(null, null, (s, e) => ShowUpdate());
            _tabAudioItem = new ToolStripMenuItem(null, null, (s, e) => ShowTabAudioSetup());
            _settingsItem = new ToolStripMenuItem(null, null, (s, e) => _remote.OpenSettings());
            _aboutItem = new ToolStripMenuItem(null, null, (s, e) => _remote.OpenAbout());
            _exitItem = new ToolStripMenuItem(null, null, (s, e) => Exit());
            _menu = new ContextMenuStrip();
            _menu.Items.AddRange(new ToolStripItem[] {
                _openItem, _stopItem, new ToolStripSeparator(),
                _settingsItem, _tabAudioItem, _updateItem, _aboutItem, new ToolStripSeparator(), _exitItem
            });
            ThemeManager.ApplyMenuRenderer(_menu);
            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;

            _icon = new NotifyIcon {
                Icon = Resources.new_flat_icon,
                ContextMenuStrip = _menu,
                Visible = true
            };
            _icon.MouseClick += (s, e) => {
                if (e.Button == MouseButtons.Left)
                    _remote.ShowRemote();
            };
            _icon.BalloonTipClicked += (s, e) => ShowUpdate();

            UpdateUi.RestartRequested += UpdateUi_RestartRequested;
            //First automatic check shortly after launch, then a few times a day (at most daily)
            _updateTimer = new Timer { Interval = 15000 };
            _updateTimer.Tick += UpdateTimer_Tick;
            _updateTimer.Start();

            ApplyStrings();
            Localization.LanguageChanged += Localization_LanguageChanged;
            UpdateMenu();

            if (showRemote)
                _remote.ShowRemote();
            else
                //Hidden: still create the window so global shortcuts and "show" requests from a second launch work
                _ = _remote.Handle;
        }

        private void ThemeManager_ThemeChanged(object sender, EventArgs e) {
            ThemeManager.ApplyMenuRenderer(_menu);
        }

        private void Localization_LanguageChanged(object sender, EventArgs e) {
            ApplyStrings();
        }

        private void ApplyStrings() {
            _icon.Text = Strings.TrayTooltip;
            _openItem.Text = Strings.TrayOpenRemote;
            _stopItem.Text = Strings.TrayStop;
            _updateItem.Text = _pendingUpdate != null
                ? string.Format(Strings.UpdateTrayItem, "v" + _pendingUpdate.Version.ToString(3))
                : Strings.UpdateCheck;
            _updateItem.Font = _pendingUpdate != null ? _openItem.Font : null;
            _tabAudioItem.Text = Strings.TrayTabAudio;
            _settingsItem.Text = Strings.MenuSettings;
            _aboutItem.Text = Strings.MenuAbout;
            _exitItem.Text = Strings.TrayExit;
        }

        private void ShowTabAudioSetup() {
            TabAudioSetupForm.ShowGuide(_remote.Visible ? _remote : null, null);
        }

        private void UpdateMenu() {
            _stopItem.Visible = _remote.IsActive;
        }

        private async void UpdateTimer_Tick(object sender, EventArgs e) {
            _updateTimer.Interval = (int)TimeSpan.FromHours(4).TotalMilliseconds;
            if (!Settings.Default.AutoCheckUpdates || DateTime.UtcNow - Settings.Default.LastUpdateCheck < TimeSpan.FromHours(20))
                return;

            try {
                var update = await Updater.CheckAsync();
                Settings.Default.LastUpdateCheck = DateTime.UtcNow;
                if (update == null || _exiting)
                    return;

                _pendingUpdate = update;
                ApplyStrings();
                if (update.Version != _announcedVersion) {
                    _announcedVersion = update.Version;
                    _icon.ShowBalloonTip(10000,
                        string.Format(Strings.UpdateAvailable, "v" + update.Version.ToString(3)),
                        Strings.UpdateBalloon, ToolTipIcon.Info);
                }
            }
            catch (Exception ex) {
                Log.WriteException("Automatic update check failed", ex);
            }
        }

        private void ShowUpdate() {
            UpdateUi.Show(_remote.Visible ? _remote : null, _pendingUpdate);
        }

        private void UpdateUi_RestartRequested(object sender, EventArgs e) {
            Log.Write("Exiting to finish the update");
            Exit();
        }

        private void Exit() {
            if (_exiting)
                return;
            _exiting = true;

            _remote.Stop();
            _remote.AllowClose();
            _remote.Close();
            ExitThread();
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
                Localization.LanguageChanged -= Localization_LanguageChanged;
                UpdateUi.RestartRequested -= UpdateUi_RestartRequested;
                _updateTimer.Dispose();
                _icon.Visible = false;
                _icon.Dispose();
                _menu.Dispose();
                _remote.Dispose();
            }
            base.Dispose(disposing);
        }

    }

}
