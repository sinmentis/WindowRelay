using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OnTopReplica.Native;

namespace OnTopReplica.TvMode {

    /// <summary>
    /// Sends a single window to the TV: borderless, covering the whole TV display.
    /// </summary>
    sealed class WindowTvSource : TvSource {

        readonly WindowHandle _window;

        bool _placed;
        bool _repositionFailed;
        IntPtr _originalStyle;
        IntPtr _originalExStyle;
        TvModeMethods.WindowPlacement _originalPlacement;

        public WindowTvSource(WindowHandle window, Screen tvScreen)
            : base(tvScreen) {
            _window = window ?? throw new ArgumentNullException(nameof(window));
        }

        public override TvSourceKind Kind {
            get { return TvSourceKind.Window; }
        }

        public WindowHandle Window {
            get { return _window; }
        }

        public override bool IsAlive {
            get { return TvModeMethods.IsWindow(_window.Handle); }
        }

        public override void PlaceOnTv() {
            var hwnd = _window.Handle;

            _originalPlacement = TvModeMethods.WindowPlacement.Create();
            if (!TvModeMethods.GetWindowPlacement(hwnd, ref _originalPlacement))
                throw new InvalidOperationException("Unable to read the window's position.");
            _originalStyle = WindowMethods.GetWindowLong(hwnd, WindowMethods.WindowLong.Style);
            _originalExStyle = WindowMethods.GetWindowLong(hwnd, WindowMethods.WindowLong.ExStyle);

            //A maximized or minimized window would snap back over the frame: normalize first
            TvModeMethods.ShowWindow(hwnd, TvModeMethods.SW_RESTORE);

            long style = _originalStyle.ToInt64() & ~(TvModeMethods.WS_CAPTION | TvModeMethods.WS_THICKFRAME);
            long exStyle = _originalExStyle.ToInt64() & ~(TvModeMethods.WS_EX_DLGMODALFRAME | TvModeMethods.WS_EX_CLIENTEDGE |
                TvModeMethods.WS_EX_STATICEDGE | TvModeMethods.WS_EX_WINDOWEDGE);
            WindowMethods.SetWindowLong(hwnd, WindowMethods.WindowLong.Style, new IntPtr(style));
            WindowMethods.SetWindowLong(hwnd, WindowMethods.WindowLong.ExStyle, new IntPtr(exStyle));
            _placed = true;

            if (!MoveToTv(TvScreen, TvModeMethods.SWP_FRAMECHANGED)) {
                RestorePlacement();
                throw new InvalidOperationException("Unable to move the window to the other screen (it may belong to an elevated application).");
            }
        }

        public void KeepOnTv() {
            var hwnd = _window.Handle;
            if (!_placed || VirtualMouseMethods.IsIconic(hwnd) || !WindowMethods.GetWindowRect(hwnd, out var rect))
                return;

            var current = Screen.FromRectangle(rect.ToRectangle());
            if (IsTvScreen(current)) {
                _repositionFailed = false;
                return;
            }

            // Players can reposition the real window when entering or leaving native fullscreen.
            foreach (var target in Screen.AllScreens) {
                if (!IsTvScreen(target))
                    continue;

                bool moved = MoveToTv(target, 0);
                if (!moved && !_repositionFailed)
                    Log.Write("Unable to move the cast window back to {0} (Win32 error {1})", target.DeviceName, Marshal.GetLastPInvokeError());
                _repositionFailed = !moved;
                return;
            }
        }

        private bool MoveToTv(Screen target, uint flags) {
            var bounds = target.Bounds;
            return TvModeMethods.SetWindowPos(_window.Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                TvModeMethods.SWP_NOZORDER | TvModeMethods.SWP_NOACTIVATE | TvModeMethods.SWP_NOOWNERZORDER | flags);
        }

        public override bool RestorePlacement(Screen returnScreen = null) {
            if (!_placed || !IsAlive)
                return false;
            _placed = false;

            var hwnd = _window.Handle;
            LeaveBrowserFullscreen(hwnd);
            WindowMethods.SetWindowLong(hwnd, WindowMethods.WindowLong.Style, _originalStyle);
            WindowMethods.SetWindowLong(hwnd, WindowMethods.WindowLong.ExStyle, _originalExStyle);
            if (!TvModeMethods.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                TvModeMethods.SWP_NOSIZE | TvModeMethods.SWP_NOMOVE | TvModeMethods.SWP_NOZORDER | TvModeMethods.SWP_NOACTIVATE | TvModeMethods.SWP_FRAMECHANGED))
                Log.Write("Unable to refresh the restored TV window frame (Win32 error {0})", Marshal.GetLastPInvokeError());

            var placement = _originalPlacement;
            bool restored = TvModeMethods.SetWindowPlacement(hwnd, ref placement);
            if (!restored)
                Log.Write("Unable to restore the TV window placement (Win32 error {0})", Marshal.GetLastPInvokeError());

            if (returnScreen == null)
                return restored;

            return MoveToScreen(hwnd, returnScreen, restored);
        }

        /// <summary>
        /// Takes Chrome or Edge out of its own fullscreen before the window is restored.
        /// </summary>
        /// <remarks>
        /// Entering fullscreen while cast, the browser saves the cast placement and borderless style
        /// as the state to return to. Restoring underneath it leaves the browser fullscreen with a
        /// mismatched frame, and leaving fullscreen later would put it back on the TV without its frame.
        /// </remarks>
        private void LeaveBrowserFullscreen(IntPtr hwnd) {
            if (!IsBrowserFullscreen(hwnd))
                return;
            var path = TvModeMethods.GetProcessImagePath(TvModeMethods.GetWindowProcessId(hwnd));
            if (TabAudioBrowsers.FromPath(path) == null)
                return;

            const uint WM_KEYDOWN = 0x0100, WM_KEYUP = 0x0101;
            const int VK_F11 = 0x7A, F11ScanCode = 0x57;
            MessagingMethods.PostMessage(hwnd, WM_KEYDOWN, new IntPtr(VK_F11), new IntPtr(1 | F11ScanCode << 16));
            MessagingMethods.PostMessage(hwnd, WM_KEYUP, new IntPtr(VK_F11), new IntPtr(unchecked((int)0xC0000001) | F11ScanCode << 16));

            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (IsBrowserFullscreen(hwnd)) {
                if (timer.ElapsedMilliseconds > 2000) {
                    Log.Write("The browser did not leave fullscreen before the cast window was restored");
                    return;
                }
                System.Threading.Thread.Sleep(20);
            }
        }

        private static bool IsBrowserFullscreen(IntPtr hwnd) {
            if (!string.Equals(WindowMethods.GetWindowClass(hwnd), "Chrome_WidgetWin_1", StringComparison.Ordinal) ||
                !WindowMethods.GetWindowRect(hwnd, out var window) || !WindowMethods.GetClientRect(hwnd, out var client))
                return false;

            // Chromium keeps a resize border around the cast window unless it is in its own fullscreen.
            var bounds = window.ToRectangle();
            var clientSize = client.ToRectangle().Size;
            return clientSize == bounds.Size && Screen.AllScreens.Any(s => s.Bounds == bounds);
        }

        private bool MoveToScreen(IntPtr hwnd, Screen target, bool restored) {
            bool maximize = _originalPlacement.ShowCmd == TvModeMethods.SW_SHOWMAXIMIZED;
            if (VirtualMouseMethods.IsIconic(hwnd)) {
                TvModeMethods.ShowWindow(hwnd, TvModeMethods.SW_RESTORE);
                if (VirtualMouseMethods.IsIconic(hwnd))
                    Log.Write("Unable to restore the minimized TV window before returning it");
            }

            if (MaximizedOnTarget(hwnd, target, maximize))
                return true;

            if (maximize)
                TvModeMethods.ShowWindow(hwnd, TvModeMethods.SW_RESTORE);

            Rectangle bounds = Rectangle.Empty;
            if (restored && WindowMethods.GetWindowRect(hwnd, out var rect))
                bounds = rect.ToRectangle();
            if (bounds.Width <= 0 || bounds.Height <= 0)
                bounds = _originalPlacement.NormalPosition.ToRectangle();

            bool onTarget = bounds.Width > 0 && bounds.Height > 0 &&
                string.Equals(Screen.FromRectangle(bounds).DeviceName, target.DeviceName, StringComparison.OrdinalIgnoreCase);
            var desired = FitToScreen(bounds, target.WorkingArea, onTarget);
            if (desired != bounds && !TvModeMethods.SetWindowPos(hwnd, IntPtr.Zero, desired.X, desired.Y, desired.Width, desired.Height,
                TvModeMethods.SWP_NOZORDER | TvModeMethods.SWP_NOACTIVATE | TvModeMethods.SWP_NOOWNERZORDER)) {
                Log.Write("Unable to move the restored TV window to {0} (Win32 error {1})", target.DeviceName, Marshal.GetLastPInvokeError());
                return false;
            }

            if (maximize) {
                TvModeMethods.ShowWindow(hwnd, TvModeMethods.SW_SHOWMAXIMIZED);
                if (!TvModeMethods.IsZoomed(hwnd))
                    Log.Write("Unable to maximize the restored TV window on {0}", target.DeviceName);
            }

            return true;
        }

        private static bool MaximizedOnTarget(IntPtr hwnd, Screen target, bool maximize) {
            return maximize && TvModeMethods.IsZoomed(hwnd) && WindowMethods.GetWindowRect(hwnd, out var rect) &&
                string.Equals(Screen.FromRectangle(rect.ToRectangle()).DeviceName, target.DeviceName, StringComparison.OrdinalIgnoreCase);
        }

        internal static Rectangle FitToScreen(Rectangle bounds, Rectangle area, bool onTarget) {
            int width = bounds.Width > 0 ? Math.Min(bounds.Width, area.Width) : Math.Min(800, area.Width);
            int height = bounds.Height > 0 ? Math.Min(bounds.Height, area.Height) : Math.Min(600, area.Height);
            if (!onTarget)
                return new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);

            return new Rectangle(
                Math.Max(area.Left, Math.Min(bounds.X, area.Right - width)),
                Math.Max(area.Top, Math.Min(bounds.Y, area.Bottom - height)), width, height);
        }

        public override IEnumerable<int> GetAudioProcessIds() {
            if (IsAlive && IsTvScreen(Screen.FromHandle(_window.Handle)))
                yield return TvModeMethods.GetWindowProcessId(_window.Handle);
        }

    }

}
