using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using OnTopReplica.Properties;
using OnTopReplica.Theming;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// About box: name, version, attribution to the original projects, license and links.
    /// </summary>
    sealed class AboutForm : Form {

        readonly Label _name;
        readonly Label _version;
        readonly Label _tagline;
        readonly SupportCard _support;
        readonly Label _supportTitle;
        readonly Label _supportDescription;
        readonly FluentButton _supportButton;
        readonly LinkLabel _projectLink;
        readonly LinkLabel _updatesLink;
        readonly LinkLabel _licenseLink;
        readonly LinkLabel _creditsLink;
        readonly Button _close;

        public AboutForm() : this(Shell.Execute) {
        }

        internal AboutForm(Action<string> openSupport) {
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

            const int width = 380;
            const int supportInset = 14;
            var layout = new FlowLayoutPanel {
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(20, 18, 20, 16)
            };

            _name = new Label { AutoSize = true, Text = "WindowRelay", Font = new Font("Segoe UI Semibold", 15f), Margin = new Padding(0) };
            _version = new Label { AutoSize = true, Margin = new Padding(1, 0, 0, 12) };
            _tagline = new Label { AutoSize = true, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 14) };

            _support = new SupportCard {
                FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(width, 0),
                Padding = new Padding(supportInset, 12, supportInset, 12), Margin = new Padding(0, 0, 0, 16)
            };
            var supportTextSize = new Size(width - 2 * supportInset, 0);
            _supportTitle = new Label {
                AutoSize = true, MaximumSize = supportTextSize, Font = Fluent.TitleFont, Margin = new Padding(0, 0, 0, 3)
            };
            _supportDescription = new Label {
                AutoSize = true, MaximumSize = supportTextSize, Margin = new Padding(0, 0, 0, 10)
            };
            _supportButton = new FluentButton {
                Glyph = FluentGlyph.Coffee, AutoSize = true, Cursor = Cursors.Hand, Margin = Padding.Empty
            };
            _supportButton.Click += (s, e) => {
                try {
                    openSupport(AppStrings.KoFiLink);
                }
                catch (Win32Exception ex) {
                    Log.WriteException("Unable to open the Ko-fi page", ex);
                    MessageBox.Show(this, AppStrings.KoFiLink + "\n\n" + ex.Message,
                        Strings.AboutSupportTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
            _support.Controls.AddRange(new Control[] { _supportTitle, _supportDescription, _supportButton });

            _projectLink = NewLink(AppStrings.ApplicationWebsite);
            _updatesLink = NewLink(null);
            _updatesLink.LinkClicked += (s, e) => UpdateUi.Show(this);
            _licenseLink = NewLink(AppStrings.MsRlLicenseLink);
            _creditsLink = NewLink(null);
            _creditsLink.LinkClicked += (s, e) => {
                var path = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "CREDITS.txt");
                if (File.Exists(path))
                    Shell.Execute(path);
            };

            _close = new Button { AutoSize = true, MinimumSize = new Size(88, 30), Anchor = AnchorStyles.Right, Margin = new Padding(0, 16, 0, 0), DialogResult = DialogResult.OK };
            var buttonRow = new Panel { Width = width, Height = 0, AutoSize = true, Margin = new Padding(0) };
            buttonRow.Controls.Add(_close);
            AcceptButton = _close;
            CancelButton = _close;

            layout.Controls.AddRange(new Control[] {
                _name, _version, _tagline, _support,
                _projectLink, _updatesLink, _licenseLink, _creditsLink,
                buttonRow
            });
            var hero = LoadHero();
            if (hero != null) {
                var outer = new FlowLayoutPanel {
                    FlowDirection = FlowDirection.TopDown,
                    WrapContents = false,
                    AutoSize = true,
                    AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    Padding = Padding.Empty,
                    Margin = Padding.Empty
                };
                int heroWidth = width + layout.Padding.Horizontal;
                outer.Controls.Add(new PictureBox {
                    Image = hero,
                    SizeMode = PictureBoxSizeMode.Zoom,
                    Size = new Size(heroWidth, heroWidth * hero.Height / hero.Width),
                    Margin = Padding.Empty
                });
                layout.Margin = Padding.Empty;
                outer.Controls.Add(layout);
                Controls.Add(outer);
            }
            else {
                Controls.Add(layout);
            }

            ApplyStrings();
            Localization.LanguageChanged += Localization_LanguageChanged;
            ThemeManager.ThemeChanged += ThemeManager_ThemeChanged;
        }

        private static Image LoadHero() {
            try {
                using (var stream = typeof(AboutForm).Assembly.GetManifestResourceStream("OnTopReplica.AboutHero.jpg")) {
                    return stream == null ? null : Image.FromStream(new MemoryStream(ReadAll(stream)));
                }
            }
            catch (Exception) {
                return null;
            }
        }

        private static byte[] ReadAll(Stream stream) {
            using (var copy = new MemoryStream()) {
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        private static LinkLabel NewLink(string url) {
            var link = new LinkLabel {
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 6),
                LinkBehavior = LinkBehavior.HoverUnderline
            };
            if (url != null)
                link.LinkClicked += (s, e) => Shell.Execute(url);
            return link;
        }

        protected override void OnLoad(EventArgs e) {
            base.OnLoad(e);
            LayoutCloseButton();
            ApplyTheme();
            ActiveControl = _close;
        }

        protected override void OnFormClosed(FormClosedEventArgs e) {
            Localization.LanguageChanged -= Localization_LanguageChanged;
            ThemeManager.ThemeChanged -= ThemeManager_ThemeChanged;
            base.OnFormClosed(e);
        }

        private void LayoutCloseButton() {
            var row = _close.Parent;
            _close.Location = new Point(row.Width - _close.Width, _close.Margin.Top);
        }

        private void ApplyStrings() {
            Text = Strings.AboutTitle;
            _version.Text = string.Format(Strings.AboutVersion, Application.ProductVersion);
            _tagline.Text = Strings.AboutTagline;
            _supportTitle.Text = Strings.AboutSupportTitle;
            _supportDescription.Text = Strings.AboutSupportDescription;
            _supportButton.Text = Strings.AboutSupportButton;
            _projectLink.Text = Strings.AboutProjectPage;
            _updatesLink.Text = Strings.UpdateCheck;
            _licenseLink.Text = Strings.AboutDividerLicense + ": " + Strings.AboutLicenseContent;
            _creditsLink.Text = Strings.AboutCreditsSourcesContent;
            _close.Text = Strings.MenuClose;
            if (IsHandleCreated)
                LayoutCloseButton();
        }

        private void Localization_LanguageChanged(object sender, EventArgs e) {
            ApplyStrings();
        }

        private void ThemeManager_ThemeChanged(object sender, EventArgs e) {
            ApplyTheme();
        }

        private void ApplyTheme() {
            ThemeManager.ApplyTheme(this);
            _version.ForeColor = Fluent.SecondaryText;
            bool dark = ThemeManager.IsDark;
            var coral = dark ? Color.FromArgb(255, 158, 149) : Color.FromArgb(171, 49, 61);
            _support.BackColor = Fluent.Mix(Fluent.CardBackground, coral, dark ? 0.09f : 0.05f);
            _support.Outline = Fluent.Mix(Fluent.CardBorder, coral, 0.28f);
            _supportDescription.ForeColor = Fluent.Mix(Fluent.SecondaryText, coral, 0.12f);
            _supportButton.GlyphColor = coral;
            _support.Invalidate(true);
        }

        sealed class SupportCard : FlowLayoutPanel {

            public Color Outline { get; set; }

            public SupportCard() {
                DoubleBuffered = true;
                ResizeRedraw = true;
            }

            protected override void OnPaintBackground(PaintEventArgs e) {
                using (var brush = new SolidBrush(Parent.BackColor))
                    e.Graphics.FillRectangle(brush, e.ClipRectangle);
                if (Width <= 1 || Height <= 1)
                    return;

                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                var bounds = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
                int radius = LogicalToDeviceUnits(10);
                Fluent.FillRound(e.Graphics, BackColor, bounds, radius);
                Fluent.StrokeRound(e.Graphics, Outline, 1f, bounds, radius);
            }
        }

    }

}
