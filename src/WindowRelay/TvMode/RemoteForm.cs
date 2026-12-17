using System;
using Microsoft.Win32;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OnTopReplica.Native;
using OnTopReplica.Properties;
using OnTopReplica.Theming;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// The app's only window. Picks a window and where to show it: on another screen (TV) with its
    /// sound, driven through a live mirror; or in a small always-on-top window on this screen (PiP),
    /// optionally cropped to an area or taking turns between several windows.
    /// </summary>
    sealed partial class RemoteForm : Form {

        sealed class DisplayItem {
            public Screen Screen;
            public string Title;
            public string Detail;
            public override string ToString() { return Title + "  ·  " + Detail; }
        }

        sealed class AudioItem {
            public string Id;
            public string Text;
            public override string ToString() { return Text; }
        }

        sealed class GroupEntry {
            public WindowHandle Window;
            public DateTime LastActivated;
        }

        const int HotKeyRemoteId = 1;
        const int HotKeyPipId = 2;

        static readonly byte[] OpacityLevels = { 255, 191, 127, 63 };

        //Setup view
        readonly TableLayoutPanel _setup;
        readonly PictureBox _appIcon;
        readonly Wordmark _setupTitle;
        readonly FluentButton _setupMore;
        readonly Label _windowLabel;
        readonly WindowList _windows;
        readonly WindowListFrame _windowsFrame;
        readonly FluentButton _refresh;
        readonly Label _targetLabel;
        readonly TargetCard _tvCard;
        readonly TargetCard _pipCard;
        readonly TableLayoutPanel _tvFields;
        readonly Label _displayLabel;
        readonly ComboBox _display;
        readonly DisplayIdentifier _identifier = new DisplayIdentifier();
        readonly Label _audioLabel;
        readonly ComboBox _audio;
        readonly Label _hint;
        readonly Label _error;
        readonly FluentButton _start;

        //Casting / PiP view
        readonly HitTransparentPanel _casting;
        readonly TableLayoutPanel _toolbar;
        readonly Label _castTitle;
        readonly ComboBox _castAudio;
        readonly CheckBox _onTop;
        readonly FluentButton _more;
        readonly FluentButton _stop;
        readonly TvMirror _mirror;
        readonly ThumbnailPanel _thumb;
        readonly Label _castHint;

        //"⋯" menu
        readonly ContextMenuStrip _moreMenu;
        readonly ToolStripMenuItem _opacityItem;
        readonly ToolStripMenuItem[] _opacityItems;
        readonly ToolStripSeparator _regionSeparator;
        readonly ToolStripMenuItem _regionItem;
        readonly ToolStripMenuItem _wholeItem;
        readonly ToolStripSeparator _opacitySeparator;
        readonly ToolStripMenuItem _settingsItem;
        readonly ToolStripMenuItem _aboutItem;
        readonly ToolStripMenuItem _exitItem;

        //Small window: notices closed windows and title changes of the windows shown
        readonly WinEventWatcher _pipWatcher = new WinEventWatcher(50, 0, new uint[,] {
            { WinEventWatcher.EVENT_OBJECT_DESTROY, WinEventWatcher.EVENT_OBJECT_DESTROY },
            { WinEventWatcher.EVENT_OBJECT_NAMECHANGE, WinEventWatcher.EVENT_OBJECT_NAMECHANGE }
        });
        IDisposable _audioWatcher;
        Timer _deviceRefreshTimer;
        readonly Timer _overlayTimer;
        PipOverlay _overlay;
        bool _chromeless;
        DateTime _overlayGraceUntil;

        TvSession _session;
        string _castWindowTitle;

        bool _pipActive;
        WindowHandle _pipWindow;
        readonly List<GroupEntry> _pipGroup = new List<GroupEntry>();

        bool _audioAvailable;
        string _audioUnavailableReason;
        bool _loading;
        bool _allowClose;
        bool _pipChosen;
        Rectangle _setupBounds;
        HashSet<IntPtr> _lastWindows = new HashSet<IntPtr>();
        readonly List<WindowEntry> _allWindows = new List<WindowEntry>();
        readonly Dictionary<IntPtr, Bitmap> _iconCache = new Dictionary<IntPtr, Bitmap>();
        readonly Dictionary<uint, string> _sourceCache = new Dictionary<uint, string>();
        readonly Timer _listRefreshTimer;

        public RemoteForm() {
            SuspendLayout();
            Icon = Resources.new_flat_icon;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            Font = new Font("Segoe UI", 9.75f);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(400, 600);
            ClientSize = new Size(460, 680);
            KeyPreview = true;

            #region Setup view

            _setup = new TableLayoutPanel {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                Padding = new Padding(20, 14, 20, 18)
            };
            _setup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            //Header: app icon, wordmark, "more" menu
            var header = Row(3, new Padding(0, 0, 0, 14));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _appIcon = new PictureBox {
                Size = new Size(28, 28),
                SizeMode = PictureBoxSizeMode.Zoom,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 10, 0)
            };
            try {
                using (var icon = new Icon(Resources.new_flat_icon, 64, 64))
                    _appIcon.Image = icon.ToBitmap();
            }
            catch (Exception) {
            }
            _setupTitle = new Wordmark {
                Font = new Font("Segoe UI Semibold", 13f),
                Anchor = AnchorStyles.Left,
                Margin = Padding.Empty
            };
            _setupMore = new FluentButton { Kind = FluentButtonKind.Subtle, Glyph = FluentGlyph.More, Size = new Size(32, 32), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            header.Controls.Add(_appIcon, 0, 0);
            header.Controls.Add(_setupTitle, 1, 0);
            header.Controls.Add(_setupMore, 2, 0);

            //Step 1: the window
            var windowHeader = Row(2, new Padding(0, 0, 0, 6));
            windowHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            windowHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _windowLabel = SectionLabel();
            _refresh = new FluentButton { Kind = FluentButtonKind.Subtle, Glyph = FluentGlyph.Refresh, Size = new Size(32, 32), Anchor = AnchorStyles.Right, Margin = Padding.Empty };
            _refresh.Click += (s, e) => LoadWindows();
            windowHeader.Controls.Add(_windowLabel, 0, 0);
            windowHeader.Controls.Add(_refresh, 1, 0);

            _windows = new WindowList { SelectionMode = SelectionMode.One };
            _windows.SelectedIndexChanged += (s, e) => UpdateSetupState();
            _windows.MouseDoubleClick += (s, e) => {
                if (e.Button == MouseButtons.Left && _windows.IndexFromPoint(e.Location) >= 0)
                    StartSelected();
            };
            _windows.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter) {
                    e.Handled = true;
                    StartSelected();
                }
            };
            _windowsFrame = new WindowListFrame(_windows) {
                Dock = DockStyle.Fill,
                MinimumSize = new Size(0, 140),
                Margin = new Padding(0, 0, 0, 18)
            };
            _windowsFrame.SearchChanged += (s, e) => ApplyWindowFilter();
            _listRefreshTimer = new Timer { Interval = 400 };
            _listRefreshTimer.Tick += (s, e) => {
                _listRefreshTimer.Stop();
                if (Visible && !IsActive)
                    LoadWindows();
            };

            //Step 2: where to show it
            _targetLabel = SectionLabel();
            _targetLabel.Margin = new Padding(0, 0, 0, 8);
            var cards = Row(2, new Padding(0, 0, 0, 10));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            _tvCard = new TargetCard(TargetCard.Art.Tv) { Dock = DockStyle.Fill, Height = 150, Margin = new Padding(0, 0, 5, 0) };
            _pipCard = new TargetCard(TargetCard.Art.Pip) { Dock = DockStyle.Fill, Height = 150, Margin = new Padding(5, 0, 0, 0) };
            _tvCard.Picked += (s, e) => ChooseTarget(false);
            _pipCard.Picked += (s, e) => ChooseTarget(true);
            cards.Controls.Add(_tvCard, 0, 0);
            cards.Controls.Add(_pipCard, 1, 0);

            //TV options: which screen, which sound output
            _tvFields = Row(2, new Padding(0, 0, 0, 2));
            _tvFields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _tvFields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            _display = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 6) };
            _display.SelectedIndexChanged += Display_Changed;
            _display.DropDown += (s, e) => IdentifyAllDisplays(0);
            _display.DropDownClosed += (s, e) => IdentifyAllDisplays(1600);
            _audio = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 6) };
            _audio.SelectedIndexChanged += Audio_Changed;
            _tvFields.Controls.Add(_displayLabel = FieldLabel(), 0, 0);
            _tvFields.Controls.Add(_display, 1, 0);
            _tvFields.Controls.Add(_audioLabel = FieldLabel(), 0, 1);
            _tvFields.Controls.Add(_audio, 1, 1);

            _hint = new Label {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 8.75f),
                Margin = new Padding(0, 4, 0, 4)
            };
            _error = new Label {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Visible = false,
                Margin = new Padding(0, 4, 0, 4)
            };
            _start = new FluentButton {
                Kind = FluentButtonKind.Accent,
                Font = new Font("Segoe UI Semibold", 10.5f),
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 10, 0, 0)
            };
            _start.Click += (s, e) => StartSelected();

            AddSetupRow(header);
            AddSetupRow(windowHeader);
            AddSetupRow(_windowsFrame, new RowStyle(SizeType.Percent, 100f));
            AddSetupRow(_targetLabel);
            AddSetupRow(cards, new RowStyle(SizeType.Absolute, 160f));
            AddSetupRow(_tvFields);
            AddSetupRow(_hint);
            AddSetupRow(_error);
            AddSetupRow(_start, new RowStyle(SizeType.Absolute, 54f));

            #endregion

            #region Casting / PiP view

            _casting = new HitTransparentPanel { Dock = DockStyle.Fill, Visible = false };

            _toolbar = new TableLayoutPanel {
                Dock = DockStyle.Top,
                ColumnCount = 5,
                RowCount = 1,
                AutoSize = true,
                Padding = new Padding(10, 6, 8, 6)
            };
            _toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            for (int i = 0; i < 4; i++)
                _toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _castTitle = new Label {
                AutoSize = false,
                Dock = DockStyle.Fill,
                AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font("Segoe UI Semibold", 9.75f),
                Margin = new Padding(0, 0, 8, 0)
            };
            _castAudio = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) };
            _castAudio.SelectedIndexChanged += CastAudio_Changed;
            _onTop = new CheckBox { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 8, 0) };
            _onTop.CheckedChanged += (s, e) => {
                TopMost = _onTop.Checked && IsActive;
                UpdateOverlayPin();
            };
            _more = new FluentButton { Kind = FluentButtonKind.Subtle, Glyph = FluentGlyph.More, Size = new Size(32, 32), Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 6, 0) };
            _stop = new FluentButton { Kind = FluentButtonKind.Standard, Glyph = FluentGlyph.Stop, AutoSize = true, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
            _stop.Click += (s, e) => Stop();

            _toolbar.Controls.Add(_castTitle, 0, 0);
            _toolbar.Controls.Add(_castAudio, 1, 0);
            _toolbar.Controls.Add(_onTop, 2, 0);
            _toolbar.Controls.Add(_more, 3, 0);
            _toolbar.Controls.Add(_stop, 4, 0);

            _mirror = new TvMirror { Dock = DockStyle.Fill };

            _thumb = new ThumbnailPanel { Dock = DockStyle.Fill, Visible = false };
            _thumb.RegionDrawn += Thumb_RegionDrawn;

            _castHint = new Label {
                Dock = DockStyle.Bottom,
                AutoSize = false,
                AutoEllipsis = true,
                Height = 26,
                TextAlign = ContentAlignment.MiddleCenter,
                Font = new Font("Segoe UI", 8.75f)
            };

            _casting.Controls.Add(_mirror);
            _casting.Controls.Add(_thumb);
            _casting.Controls.Add(_castHint);
            _casting.Controls.Add(_toolbar);

            #endregion

            #region Menu

            _opacityItems = OpacityLevels.Select(level => new ToolStripMenuItem(null, null, (s, a) => SetOpacity(level)) { Tag = level }).ToArray();
            _opacityItem = new ToolStripMenuItem();
            _opacityItem.DropDownItems.AddRange(_opacityItems);
            _opacitySeparator = new ToolStripSeparator();
            _regionItem = new ToolStripMenuItem(null, null, (s, a) => BeginRegionSelection());
            _wholeItem = new ToolStripMenuItem(null, null, (s, a) => ShowWholeWindow());
            _regionSeparator = new ToolStripSeparator();
            _settingsItem = new ToolStripMenuItem(null, null, (s, a) => OpenSettings());
            _aboutItem = new ToolStripMenuItem(null, null, (s, a) => OpenAbout());
            _exitItem = new ToolStripMenuItem(null, null, (s, a) => ExitRequested?.Invoke(this, EventArgs.Empty));

            _moreMenu = new ContextMenuStrip();
            _moreMenu.Items.AddRange(new ToolStripItem[] {
                _opacityItem, _opacitySeparator,
                _regionItem, _wholeItem, _regionSeparator,
                _settingsItem, _aboutItem, new ToolStripSeparator(), _exitItem
            });
            _moreMenu.Opening += MoreMenu_Opening;
            _more.Click += (s, e) => _moreMenu.Show(_more, new Point(0, _more.Height));
            _setupMore.Click += (s, e) => _moreMenu.Show(_setupMore, new Point(_setupMore.Width - _moreMenu.Width, _setupMore.Height));

            #endregion

            _pipWatcher.Changed += (s, e) => PipWindowsChanged();
            //Displays and audio devices come and go: refresh the lists (coalesced) when they do
            _deviceRefreshTimer = new Timer { Interval = 300 };
            _deviceRefreshTimer.Tick += (s, e) => {
                _deviceRefreshTimer.Stop();
                RefreshDevices();
            };
            SystemEvents.DisplaySettingsChanged += SystemEvents_DisplaySettingsChanged;
            _overlayTimer = new Timer { Interval = 150 };
            _overlayTimer.Tick += (s, e) => UpdateOverlayVisibility();

            Controls.Add(_setup);
            Controls.Add(_casting);
            //Scales every logical size above to the screen DPI
            ResumeLayout(false);

            ApplyStrings();

            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
            Localization.LanguageChanged += Localization_LanguageChanged;
        }

        /// <summary>Raised when the user asks to quit the application.</summary>
        public event EventHandler ExitRequested;

        /// <summary>Raised when casting or the small window starts or stops.</summary>
        public event EventHandler CastingChanged;

        /// <summary>True while a window is shown on the TV.</summary>
        public bool IsCasting {
            get { return _session != null && _session.IsActive; }
        }

        /// <summary>True while a window is shown on the TV or in the small window.</summary>
        public bool IsActive {
            get { return IsCasting || _pipActive; }
        }

        /// <summary>Lets the form close for real (instead of hiding to the tray).</summary>
        public void AllowClose() {
            _allowClose = true;
        }

        /// <summary>Brings the window to front, refreshing the lists if idle.</summary>
        public void ShowRemote(bool activate = true) {
            if (!Visible)
                Show();
            if (WindowState == FormWindowState.Minimized)
                WindowState = FormWindowState.Normal;
            if (!IsActive)
                ReloadLists();
            if (activate)
                Activate();
        }

        /// <summary>Stops whatever is being shown and goes back to the setup view.</summary>
        public void Stop() {
            StopCasting(null);
            StopPip(null);
        }

        #region Window messages, hotkeys

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            HookMethods.RegisterShellHookWindow(Handle);
            RefreshHotKeys();
        }

        protected override void OnHandleDestroyed(EventArgs e) {
            SuspendHotKeys();
            HookMethods.DeregisterShellHookWindow(Handle);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == (int)SingleInstance.ShowMessage && SingleInstance.ShowMessage != 0) {
                ShowRemote();
                return;
            }
            if (m.Msg == HotKeyMethods.WM_HOTKEY) {
                HandleHotKey(m.WParam.ToInt32());
                return;
            }
            if (_chromeless && ChromelessWndProc(ref m))
                return;
            if (HookMethods.WM_SHELLHOOKMESSAGE != 0 && m.Msg == HookMethods.WM_SHELLHOOKMESSAGE) {
                int code = (int)m.WParam.ToInt64();
                if (code == HookMethods.HSHELL_WINDOWACTIVATED || code == HookMethods.HSHELL_RUDEAPPACTIVATED)
                    GroupWindowActivated(m.LParam);
                else if (code == HookMethods.HSHELL_WINDOWCREATED || code == HookMethods.HSHELL_WINDOWDESTROYED || code == HookMethods.HSHELL_REDRAW)
                    ScheduleWindowListRefresh();
            }
            base.WndProc(ref m);
        }

        /// <summary>Unregisters the global shortcuts (while they are being edited).</summary>
        public void SuspendHotKeys() {
            if (!IsHandleCreated)
                return;
            HotKeyMethods.UnregisterHotKey(Handle, HotKeyRemoteId);
            HotKeyMethods.UnregisterHotKey(Handle, HotKeyPipId);
        }

        /// <summary>Registers the global shortcuts from the settings.</summary>
        public void RefreshHotKeys() {
            if (!IsHandleCreated)
                return;
            SuspendHotKeys();
            RegisterHotKey(HotKeyRemoteId, Settings.Default.HotKeyShowHide);
            RegisterHotKey(HotKeyPipId, Settings.Default.HotKeyCloneCurrent);
        }

        private void RegisterHotKey(int id, string spec) {
            if (string.IsNullOrWhiteSpace(spec))
                return;
            try {
                HotKeyMethods.TranslateStringToKeyValues(spec, out int modifiers, out int key);
                if (!HotKeyMethods.RegisterHotKey(Handle, id, modifiers, key))
                    Log.Write("Unable to register hotkey {0} (already in use?)", spec);
            }
            catch (ArgumentException ex) {
                Log.WriteException("Invalid hotkey " + spec, ex);
            }
        }

        private void HandleHotKey(int id) {
            if (id == HotKeyRemoteId) {
                if (Visible && ContainsFocus && WindowState != FormWindowState.Minimized)
                    Hide();
                else
                    ShowRemote();
            }
            else if (id == HotKeyPipId) {
                if (IsCasting)
                    return;
                var window = Win32Helper.GetCurrentForegroundWindow();
                if (window == null || window.Handle == IntPtr.Zero)
                    return;
                if (TvModeMethods.GetWindowProcessId(window.Handle) == Process.GetCurrentProcess().Id)
                    return;

                if (!Visible)
                    Show();
                if (_pipActive)
                    ShowPipGroup(new[] { window });
                else
                    StartPip(new[] { window });
            }
        }

        #endregion

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);

            ApplyTheme();
            ReloadLists();

            try {
                _audioWatcher = AudioInterop.WatchEndpoints(ScheduleDeviceRefresh);
            }
            catch (Exception ex) {
                Log.WriteException("Unable to watch audio devices", ex);
            }
        }

        protected override void OnActivated(EventArgs e) {
            base.OnActivated(e);
            //Coming back to the app: the open windows may have changed meanwhile
            ScheduleWindowListRefresh();
            if (_session != null)
                TabAudioBridge.Instance?.RequestStatus();
        }

        protected override void OnKeyDown(KeyEventArgs e) {
            if (e.KeyCode == Keys.Escape && _thumb.DrawMouseRegions) {
                EndRegionSelection();
                e.Handled = true;
                return;
            }
            if (e.KeyData == (Keys.Control | Keys.F) && _setup.Visible) {
                _windowsFrame.FocusSearch();
                e.Handled = e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (!_allowClose && e.CloseReason == CloseReason.UserClosing) {
                //Lives in the tray: closing just hides the window (casting and PiP keep going)
                e.Cancel = true;
                Hide();
                return;
            }

            Stop();
            base.OnFormClosing(e);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
                Localization.LanguageChanged -= Localization_LanguageChanged;
                _session?.Dispose();
                SystemEvents.DisplaySettingsChanged -= SystemEvents_DisplaySettingsChanged;
                _audioWatcher?.Dispose();
                _pipWatcher.Dispose();
                _deviceRefreshTimer.Dispose();
                _overlayTimer.Dispose();
                _overlay?.Dispose();
                _identifier.Dispose();
                _moreMenu.Dispose();
                _listRefreshTimer.Dispose();
                foreach (var icon in _iconCache.Values)
                    icon?.Dispose();
                _iconCache.Clear();
            }
            base.Dispose(disposing);
        }

        #region Menu actions

        private void MoreMenu_Opening(object sender, System.ComponentModel.CancelEventArgs e) {
            bool active = IsActive;
            _opacityItem.Visible = active;
            _opacitySeparator.Visible = active;
            _regionItem.Visible = _pipActive;
            _wholeItem.Visible = _pipActive;
            _wholeItem.Enabled = _thumb.SelectedRegion != null;
            _regionSeparator.Visible = _pipActive;
            foreach (var item in _opacityItems)
                item.Checked = (byte)item.Tag == Settings.Default.Opacity;
        }

        private void SetOpacity(byte level) {
            Settings.Default.Opacity = level;
            if (IsActive)
                ApplySavedOpacity();
        }

        internal void OpenSettings() {
            SuspendHotKeys();
            try {
                using (var form = new SettingsForm()) {
                    ShowModal(form);
                    var settings = Settings.Default;
                    if (settings.HotKeyShowHide != form.RemoteHotKey || settings.HotKeyCloneCurrent != form.PipHotKey) {
                        settings.HotKeyShowHide = form.RemoteHotKey;
                        settings.HotKeyCloneCurrent = form.PipHotKey;
                        settings.Save();
                    }
                }
            }
            finally {
                RefreshHotKeys();
            }
        }

        internal void OpenAbout() {
            using (var form = new AboutForm())
                ShowModal(form);
        }

        /// <summary>
        /// Shows a dialog that stays above this (possibly top-most) window: a dialog hidden behind
        /// it would leave the whole window disabled with no way to close the dialog.
        /// </summary>
        private void ShowModal(Form dialog) {
            if (!Visible || WindowState == FormWindowState.Minimized)
                dialog.StartPosition = FormStartPosition.CenterScreen;
            dialog.TopMost = TopMost;
            dialog.Shown += (s, e) => dialog.Activate();
            dialog.ShowDialog(this);
        }

        #endregion

    }

}
