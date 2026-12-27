using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OnTopReplica.Native;
using OnTopReplica.Theming;

namespace OnTopReplica.TvMode {

    partial class RemoteForm {

        #region Theme

        private void ThemeManager_ThemeChanged(object sender, EventArgs e) {
            ApplyTheme();
        }

        private void ApplyTheme() {
            ThemeManager.ApplyTheme(this);
            ThemeManager.ApplyMenuRenderer(_moreMenu);

            var muted = Fluent.SecondaryText;
            _hint.ForeColor = muted;
            _castHint.ForeColor = muted;
            _error.ForeColor = Fluent.ErrorText;
            _windowLabel.ForeColor = muted;
            _targetLabel.ForeColor = muted;
            _setupTitle.ForeColor = ThemeManager.TextColor;

            //The whole setup view sits on the window background (no grey bands behind the rows)
            SetBackground(_setup, ThemeManager.WindowBackground);
            _windowsFrame.ApplyTheme();
            _casting.BackColor = ThemeManager.WindowBackground;
            _toolbar.BackColor = ThemeManager.SurfaceBackground;
            _castHint.BackColor = ThemeManager.WindowBackground;
            _stop.GlyphColor = ThemeManager.IsDark ? Color.FromArgb(255, 153, 164) : Color.FromArgb(196, 43, 28);
            _mirror.BackColor = ThemeManager.IsDark ? Color.FromArgb(20, 20, 20) : Color.FromArgb(40, 40, 40);
            _mirror.Invalidate();
            _thumb.SetPlaceholderForeColor(muted);
            _overlay?.ApplyTheme();

            UpdateSetupState();
            Invalidate(true);
        }

        private static void SetBackground(Control root, Color color) {
            foreach (Control child in root.Controls) {
                if (child is TableLayoutPanel || child is Label || child is PictureBox)
                    child.BackColor = child is Label ? Color.Transparent : color;
                if (child is TableLayoutPanel)
                    SetBackground(child, color);
            }
            root.BackColor = color;
        }

        private static TableLayoutPanel Row(int columns, Padding margin) {
            return new TableLayoutPanel {
                Dock = DockStyle.Fill,
                ColumnCount = columns,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = margin,
                Padding = Padding.Empty
            };
        }

        private void AddSetupRow(Control control, RowStyle style = null) {
            _setup.RowStyles.Add(style ?? new RowStyle(SizeType.AutoSize));
            _setup.Controls.Add(control, 0, _setup.RowStyles.Count - 1);
        }

        private static Label SectionLabel() {
            return new Label {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Font = new Font("Segoe UI Semibold", 9f),
                Margin = Padding.Empty
            };
        }

        private static Label FieldLabel() {
            return new Label {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 3, 14, 6)
            };
        }

        #endregion

        #region Language

        private void Localization_LanguageChanged(object sender, EventArgs e) {
            SuspendLayout();
            ApplyStrings();

            //Item texts depend on the language too: rename them in place, keeping the selections
            _loading = true;
            var displays = _display.Items.Cast<DisplayItem>().ToList();
            LabelDisplays(displays);
            for (int i = 0; i < displays.Count; i++)
                _display.Items[i] = displays[i];
            foreach (var combo in new[] { _audio, _castAudio }) {
                if (combo.Items.Count == 0)
                    continue;
                var none = (AudioItem)combo.Items[0];
                none.Text = Strings.TvModeAudioNone;
                combo.Items[0] = none;
            }
            _loading = false;

            if (IsCasting)
                ShowCastAudioError();
            else
                UpdateSetupState();
            ResumeLayout(true);
        }

        /// <summary>Assigns every fixed string in the current interface language.</summary>
        private void ApplyStrings() {
            Text = "WindowRelay v" + Updater.CurrentVersion.ToString(3);
            _setupMore.Tip = Strings.SetupMore;
            _more.Tip = Strings.SetupMore;
            _windowLabel.Text = Strings.SetupPickWindow;
            _windowsFrame.EmptyText = _allWindows.Count == 0 ? Strings.TvModeNoWindows : Strings.SetupNoMatches;
            _windowsFrame.SearchPlaceholder = Strings.SetupSearch;
            _refresh.Tip = Strings.TvModeRefresh;
            _targetLabel.Text = Strings.SetupPickTarget;
            _tvCard.Text = Strings.TargetTvTitle;
            _tvCard.Description = Strings.TargetTvDesc;
            _tvCard.UnavailableText = Strings.TargetNeedsScreen;
            _pipCard.Text = Strings.TargetPipTitle;
            _pipCard.Description = Strings.TargetPipDesc;
            _displayLabel.Text = Strings.TvModeScreen;
            _audioLabel.Text = Strings.TvModeAudioDevice;
            _onTop.Text = Strings.TvModeOnTop;
            _stop.Text = Strings.TrayStop;
            _opacityItem.Text = Strings.MenuOpacity;
            _opacityItems[0].Text = Strings.MenuOp100;
            _opacityItems[1].Text = Strings.MenuOp75;
            _opacityItems[2].Text = Strings.MenuOp50;
            _opacityItems[3].Text = Strings.MenuOp25;
            _regionItem.Text = Strings.MenuSelectRegion;
            _wholeItem.Text = Strings.MenuWholeWindow;
            _settingsItem.Text = Strings.MenuSettings;
            _aboutItem.Text = Strings.MenuAbout;
            _exitItem.Text = Strings.TrayExit;

            if (_overlay != null) {
                _overlay.PinButton.Tip = Strings.PipPin;
                _overlay.MoreButton.Tip = Strings.SetupMore;
                _overlay.CloseButton.Tip = Strings.PipClose;
            }
            if (_pipActive) {
                UpdatePipTitle();
                if (_thumb.DrawMouseRegions)
                    _overlay.Hint = Strings.PipRegionHint;
                else if (!string.IsNullOrEmpty(_overlay.Hint))
                    _overlay.Hint = Strings.PipViewHint;
            }
            else {
                _castHint.Text = Strings.TvModeMirrorHint;
                if (_castWindowTitle != null)
                    _castTitle.Text = string.Format(Strings.TvModeCasting, _castWindowTitle);
                ShowCastAudioError();
            }
        }

        #endregion

    }

}
