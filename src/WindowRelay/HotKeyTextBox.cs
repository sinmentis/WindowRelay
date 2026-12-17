using System;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace OnTopReplica {
    
    class HotKeyTextBox : TextBox {

        string _shortcut = string.Empty;
        string _unboundText = string.Empty;

        public event EventHandler ShortcutChanged;

        public string Shortcut {
            get { return _shortcut; }
            set {
                var shortcut = value ?? string.Empty;
                if (_shortcut == shortcut)
                    return;
                _shortcut = shortcut;
                UpdateText();
                ShortcutChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        public string UnboundText {
            get { return _unboundText; }
            set {
                _unboundText = value;
                UpdateText();
            }
        }

        private void UpdateText() {
            Text = _shortcut.Length == 0 ? _unboundText : _shortcut;
        }

        protected override void OnCreateControl() {
            ReadOnly = true;

            base.OnCreateControl();
        }

        readonly Keys[] IgnoredKeys = new Keys[] {
            Keys.ControlKey,
            Keys.Control,
            Keys.Alt,
            Keys.Menu,
            Keys.ShiftKey,
            Keys.Shift,
            Keys.LWin,
            Keys.RWin
        };

        readonly Keys[] CancelKeys = new Keys[] {
            Keys.Back,
            Keys.Escape
        };

        protected override void OnKeyUp(KeyEventArgs e) {
            // Tab may have moved focus here on key down.
            if (e.KeyCode == Keys.Tab && !e.Control && !e.Alt) {
                base.OnKeyUp(e);
                return;
            }

            if (CancelKeys.Contains(e.KeyCode)) {
                Shortcut = string.Empty;
            }
            else if (!IgnoredKeys.Contains(e.KeyCode)) {
                var sb = new StringBuilder();
                if (e.Control)
                    sb.Append("[CTRL]+");
                if (e.Alt)
                    sb.Append("[ALT]+");
                if (e.Shift)
                    sb.Append("[SHIFT]+");
                sb.Append(e.KeyCode.ToString());

                Shortcut = sb.ToString();
            }
            
            e.Handled = true;
            base.OnKeyUp(e);
        }

    }

}
