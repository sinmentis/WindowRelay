using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security;
using System.Windows.Forms;
using OnTopReplica.Properties;
using OnTopReplica.Theming;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// Settings apply immediately, except shortcuts, which are saved and re-registered when the form closes.
    /// </summary>
    sealed class SettingsForm : Form {

        sealed class LanguageEntry {
            public string Name;
            public string Culture;
            public Image Flag;
        }

        static readonly LanguageEntry[] Languages = {
            new LanguageEntry { Name = "English", Culture = "en-US", Flag = Resources.flag_usa },
            new LanguageEntry { Name = "简体中文", Culture = "zh-CN", Flag = Resources.flag_china },
            new LanguageEntry { Name = "繁體中文", Culture = "zh-TW", Flag = Resources.flag_taiwan },
            new LanguageEntry { Name = "Čeština", Culture = "cs-CZ", Flag = Resources.flag_czech },
            new LanguageEntry { Name = "Dansk", Culture = "da-DK", Flag = Resources.flag_danish },
            new LanguageEntry { Name = "Deutsch", Culture = "de-DE", Flag = Resources.flag_germany },
            new LanguageEntry { Name = "Español", Culture = "es-ES", Flag = Resources.flag_spanish },
            new LanguageEntry { Name = "Italiano", Culture = "it-IT", Flag = Resources.flag_ita },
            new LanguageEntry { Name = "Norsk", Culture = "nb-NO", Flag = Resources.flag_norway },
            new LanguageEntry { Name = "Polski", Culture = "pl-PL", Flag = Resources.flag_poland },
            new LanguageEntry { Name = "Português (Brasil)", Culture = "pt-BR", Flag = Resources.flag_brazil },
            new LanguageEntry { Name = "Português (Portugal)", Culture = "pt-PT", Flag = Resources.flag_portugal },
            new LanguageEntry { Name = "Suomi", Culture = "fi-FI", Flag = Resources.flag_finland },
            new LanguageEntry { Name = "Türkçe", Culture = "tr-TR", Flag = Resources.flag_turkey },
            new LanguageEntry { Name = "Русский", Culture = "ru-RU", Flag = Resources.flag_russia },
            new LanguageEntry { Name = "日本語", Culture = "ja-JP", Flag = Resources.flag_japan },
        };

        readonly Label _languageLabel;
        readonly ImageComboBox _language;
        readonly ImageList _flags;
        readonly Label _themeLabel;
        readonly ComboBox _theme;
        readonly StartupRegistration _startup;
        readonly CheckBox _autoStart;
        readonly Label _startupStatus;
        readonly Label _castingLabel;
        readonly CheckBox _returnWindowOnStop;
        readonly Label _hotkeysLabel;
        readonly Label _remoteKeyLabel;
        readonly HotKeyTextBox _remoteKey;
        readonly Button _unbindRemote;
        readonly Label _pipKeyLabel;
        readonly HotKeyTextBox _pipKey;
        readonly Button _unbindPip;
        readonly Label _hotkeyHint;
        readonly Label _updatesLabel;
        readonly CheckBox _autoUpdate;
        readonly Button _checkNow;
        readonly Button _close;
        bool _loading;
        StartupRegistration.State? _startupState;
        string _startupError;

        public SettingsForm() : this(new StartupRegistration()) {
        }

        internal SettingsForm(StartupRegistration startup) {
            _startup = startup;
            Icon = Resources.new_flat_icon;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            Font = new Font("Segoe UI", 9.75f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            KeyPreview = true;

            var layout = new TableLayoutPanel {
                ColumnCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18, 16, 18, 14)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            _flags = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };
            _language = new ImageComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, IconList = _flags, Margin = new Padding(0, 3, 0, 8) };
            foreach (var entry in Languages) {
                _flags.Images.Add(entry.Flag);
                _language.Items.Add(new ImageComboBoxItem(entry.Name, _flags.Images.Count - 1) { Tag = entry.Culture });
            }
            _language.SelectedIndexChanged += Language_Changed;

            _theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 8) };
            _theme.Items.AddRange(new object[] { string.Empty, string.Empty, string.Empty });
            _theme.SelectedIndexChanged += Theme_Changed;

            _remoteKey = new HotKeyTextBox();
            _pipKey = new HotKeyTextBox();

            _hotkeyHint = new Label { AutoSize = true, MaximumSize = new Size(LogicalToDeviceUnits(380), 0), Margin = new Padding(0, 2, 0, 10) };
            _close = new Button { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 4, 0, 0), DialogResult = DialogResult.OK };
            //No CancelButton: Esc is how a shortcut box is cleared
            AcceptButton = _close;

            int row = 0;
            layout.Controls.Add(_languageLabel = FieldLabel(), 0, row);
            layout.Controls.Add(_language, 1, row++);
            layout.Controls.Add(_themeLabel = FieldLabel(), 0, row);
            layout.Controls.Add(_theme, 1, row++);
            _autoStart = new CheckBox {
                AutoSize = true, Enabled = false, Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 0, 8), MaximumSize = new Size(LogicalToDeviceUnits(380), 0)
            };
            _autoStart.CheckedChanged += AutoStart_Changed;
            layout.Controls.Add(_autoStart, 0, row);
            layout.SetColumnSpan(_autoStart, 2);
            row++;
            _startupStatus = new Label {
                AutoSize = true, Visible = false, Margin = new Padding(0, 0, 0, 8),
                MaximumSize = new Size(LogicalToDeviceUnits(380), 0)
            };
            layout.Controls.Add(_startupStatus, 0, row);
            layout.SetColumnSpan(_startupStatus, 2);
            row++;
            _castingLabel = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), Margin = new Padding(0, 10, 0, 4) };
            layout.Controls.Add(_castingLabel, 0, row);
            layout.SetColumnSpan(_castingLabel, 2);
            row++;
            _returnWindowOnStop = new CheckBox {
                AutoSize = true, Checked = Settings.Default.ReturnWindowOnStop, Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 0, 8), MaximumSize = new Size(LogicalToDeviceUnits(380), 0)
            };
            _returnWindowOnStop.CheckedChanged += (s, e) => Settings.Default.ReturnWindowOnStop = _returnWindowOnStop.Checked;
            layout.Controls.Add(_returnWindowOnStop, 0, row);
            layout.SetColumnSpan(_returnWindowOnStop, 2);
            row++;
            _hotkeysLabel = new Label { AutoSize = true, Font = new Font("Segoe UI Semibold", 9.75f), Margin = new Padding(0, 10, 0, 4) };
            layout.Controls.Add(_hotkeysLabel, 0, row);
            layout.SetColumnSpan(_hotkeysLabel, 2);
            row++;
            layout.Controls.Add(_remoteKeyLabel = FieldLabel(), 0, row);
            layout.Controls.Add(HotKeyField(_remoteKey, out _unbindRemote), 1, row++);
            layout.Controls.Add(_pipKeyLabel = FieldLabel(), 0, row);
            layout.Controls.Add(HotKeyField(_pipKey, out _unbindPip), 1, row++);
            layout.Controls.Add(_hotkeyHint, 0, row);
            layout.SetColumnSpan(_hotkeyHint, 2);
            row++;
            _updatesLabel = new Label { AutoSize = true, Font = _hotkeysLabel.Font, Margin = new Padding(0, 6, 0, 4) };
            layout.Controls.Add(_updatesLabel, 0, row);
            layout.SetColumnSpan(_updatesLabel, 2);
            row++;
            _autoUpdate = new CheckBox { AutoSize = true, Checked = Settings.Default.AutoCheckUpdates, Margin = new Padding(0, 4, 12, 8), Anchor = AnchorStyles.Left };
            _autoUpdate.CheckedChanged += (s, e) => Settings.Default.AutoCheckUpdates = _autoUpdate.Checked;
            _checkNow = new Button { AutoSize = true, Margin = new Padding(0, 0, 0, 8), Anchor = AnchorStyles.Left };
            _checkNow.Click += (s, e) => UpdateUi.Show(this);
            var updateRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            updateRow.Controls.AddRange(new Control[] { _autoUpdate, _checkNow });
            layout.Controls.Add(updateRow, 0, row);
            layout.SetColumnSpan(updateRow, 2);
            row++;
            layout.Controls.Add(_close, 1, row);
            Controls.Add(layout);

            _remoteKey.Shortcut = Settings.Default.HotKeyShowHide;
            _pipKey.Shortcut = Settings.Default.HotKeyCloneCurrent;
            LoadSelections();
            ApplyStrings();

            Localization.LanguageChanged += Localization_LanguageChanged;
            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
        }

        /// <summary>The shortcuts as edited (applied by the owner after closing).</summary>
        public string RemoteHotKey { get { return _remoteKey.Shortcut; } }

        public string PipHotKey { get { return _pipKey.Shortcut; } }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            ThemeManager.ApplyTheme(this);
            RefreshStartupState();
        }

        protected override void OnActivated(EventArgs e) {
            base.OnActivated(e);
            RefreshStartupState();
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            Localization.LanguageChanged -= Localization_LanguageChanged;
            ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
            base.OnFormClosed(e);
        }

        protected override void Dispose(bool disposing) {
            if (disposing)
                _flags.Dispose();
            base.Dispose(disposing);
        }

        private static Label FieldLabel() {
            return new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 3, 14, 8) };
        }

        private TableLayoutPanel HotKeyField(HotKeyTextBox key, out Button unbind) {
            var row = new TableLayoutPanel {
                ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill,
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MinimumSize = new Size(240, 0), Margin = new Padding(0, 0, 0, 6)
            };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            key.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            key.MinimumSize = new Size(LogicalToDeviceUnits(140), 0);
            key.Margin = new Padding(0, 0, 8, 0);
            var button = new FluentButton { AutoSize = true, Enabled = false, Margin = Padding.Empty };
            button.Click += (s, e) => key.Shortcut = string.Empty;
            key.ShortcutChanged += (s, e) => button.Enabled = key.Shortcut.Length > 0;
            row.Controls.Add(key, 0, 0);
            row.Controls.Add(button, 1, 0);
            unbind = button;
            return row;
        }

        private static void ApplyHotKeyStrings(string label, HotKeyTextBox key, Button unbind) {
            key.AccessibleName = label;
            key.UnboundText = Strings.SettingsHotKeyUnbound;
            unbind.Text = Strings.SettingsHotKeyUnbind;
            unbind.AccessibleName = $"{unbind.Text}: {label}";
        }

        private void LoadSelections() {
            _loading = true;

            var current = CultureInfo.CurrentUICulture;
            int index = 0;
            for (int i = 0; i < Languages.Length; i++) {
                var culture = CultureInfo.GetCultureInfo(Languages[i].Culture);
                if (culture.Equals(current)) {
                    index = i;
                    break;
                }
                if (culture.TwoLetterISOLanguageName == current.TwoLetterISOLanguageName && index == 0)
                    index = i;
            }
            _language.SelectedIndex = index;

            switch (ThemeManager.Preference) {
                case "Light": _theme.SelectedIndex = 1; break;
                case "Dark": _theme.SelectedIndex = 2; break;
                default: _theme.SelectedIndex = 0; break;
            }

            _loading = false;
        }

        private void ApplyStrings() {
            Text = Strings.SettingsTitle;
            _languageLabel.Text = Strings.SettingsLanguageTitle;
            _themeLabel.Text = Strings.SettingsThemeTitle;
            _autoStart.Text = Strings.SettingsAutoStart;
            ApplyStartupStatus();
            _castingLabel.Text = Strings.SettingsCastingTitle;
            _returnWindowOnStop.Text = Strings.SettingsReturnWindowOnStop;
            _hotkeysLabel.Text = Strings.SettingsHotKeyTitle;
            _remoteKeyLabel.Text = Strings.SettingsHotKeyRemote;
            _pipKeyLabel.Text = Strings.SettingsHotKeyPip;
            ApplyHotKeyStrings(_remoteKeyLabel.Text, _remoteKey, _unbindRemote);
            ApplyHotKeyStrings(_pipKeyLabel.Text, _pipKey, _unbindPip);
            _hotkeyHint.Text = Strings.SettingsHotKeyHint;
            _updatesLabel.Text = Strings.SettingsUpdatesTitle;
            _autoUpdate.Text = Strings.SettingsAutoUpdate;
            _checkNow.Text = Strings.UpdateCheckNow;
            _close.Text = Strings.MenuClose;

            _loading = true;
            int theme = _theme.SelectedIndex;
            _theme.Items[0] = Strings.SettingsThemeSystem;
            _theme.Items[1] = Strings.SettingsThemeLight;
            _theme.Items[2] = Strings.SettingsThemeDark;
            _theme.SelectedIndex = theme;
            _loading = false;
        }

        private void Language_Changed(object sender, EventArgs e) {
            if (_loading || !(_language.SelectedItem is ImageComboBoxItem item))
                return;

            var culture = CultureInfo.GetCultureInfo((string)item.Tag);
            Settings.Default.Language = culture;
            Localization.Apply(culture);
        }

        private void Theme_Changed(object sender, EventArgs e) {
            if (_loading)
                return;

            switch (_theme.SelectedIndex) {
                case 1: ThemeManager.SetPreference("Light"); break;
                case 2: ThemeManager.SetPreference("Dark"); break;
                default: ThemeManager.SetPreference("System"); break;
            }
        }

        private void AutoStart_Changed(object sender, EventArgs e) {
            if (_loading)
                return;

            try {
                ApplyStartupState(_startup.SetEnabled(_autoStart.Checked));
            }
            catch (Exception ex) when (IsStartupError(ex)) {
                ApplyStartupState(_startupState, ex);
            }
        }

        private void RefreshStartupState() {
            try {
                ApplyStartupState(_startup.Read());
            }
            catch (Exception ex) when (IsStartupError(ex)) {
                ApplyStartupState(null, ex);
            }
        }

        private void ApplyStartupState(StartupRegistration.State? state, Exception error = null) {
            if (error != null)
                Log.WriteException("Windows startup setting failed", error);
            _startupState = state;
            _startupError = error?.Message;
            _loading = true;
            try {
                _autoStart.Checked = state == StartupRegistration.State.On;
                _autoStart.Enabled = state.HasValue;
            }
            finally {
                _loading = false;
            }
            ApplyStartupStatus();
        }

        private void ApplyStartupStatus() {
            _startupStatus.Text = _startupError != null
                ? string.Format(Strings.SettingsAutoStartError, _startupError)
                : _startupState == StartupRegistration.State.Blocked ? Strings.SettingsAutoStartBlocked : string.Empty;
            _startupStatus.Visible = _startupStatus.Text.Length > 0;
        }

        private static bool IsStartupError(Exception ex) {
            return ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                ex is SecurityException || ex is InvalidOperationException;
        }

        private void Localization_LanguageChanged(object sender, EventArgs e) {
            ApplyStrings();
        }

        private void ThemeManager_ThemeChanged(object sender, EventArgs e) {
            ThemeManager.ApplyTheme(this);
        }

    }

}
