using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;
using OnTopReplica;
using OnTopReplica.Native;
using OnTopReplica.Properties;
using OnTopReplica.TvMode;

static class Program {

    [STAThread]
    static int Main(string[] args) {
        try {
            SettingsDefaults();
            WindowGeometry();
            if (args.Contains("--native"))
                NativePlacement();
            Console.WriteLine("WindowRelay stop-casting tests passed.");
            return 0;
        }
        catch (Exception ex) {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    static void SettingsDefaults() {
        Equal(true, new SettingsData().ReturnWindowOnStop, "new settings default to on");
        Equal(true, ReadSettings("{}").ReturnWindowOnStop, "older settings without the field default to on");
        Equal(false, ReadSettings("{\"ReturnWindowOnStop\":false}").ReturnWindowOnStop, "explicit off is read");
        Equal(true, ReadSettings("{\"ReturnWindowOnStop\":true}").ReturnWindowOnStop, "explicit on is read");

        var settings = new SettingsData { ReturnWindowOnStop = false };
        using var stream = new MemoryStream();
        new DataContractJsonSerializer(typeof(SettingsData)).WriteObject(stream, settings);
        stream.Position = 0;
        Equal(false, ((SettingsData)new DataContractJsonSerializer(typeof(SettingsData)).ReadObject(stream)).ReturnWindowOnStop,
            "explicit off survives serialization");
    }

    static SettingsData ReadSettings(string json) {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return (SettingsData)new DataContractJsonSerializer(typeof(SettingsData)).ReadObject(stream);
    }

    static void WindowGeometry() {
        var primary = new Rectangle(0, 0, 1920, 1040);
        var left = new Rectangle(-1920, 0, 1920, 1040);
        var normal = new Rectangle(200, 100, 800, 600);

        Equal(normal, WindowTvSource.FitToScreen(normal, primary, true), "visible window keeps its position");
        Equal(new Rectangle(560, 220, 800, 600), WindowTvSource.FitToScreen(normal, primary, false),
            "window from another screen is centered");
        Equal(new Rectangle(-1360, 220, 800, 600), WindowTvSource.FitToScreen(normal, left, false),
            "negative screen coordinates are supported");
        Equal(new Rectangle(-1920, 440, 800, 600),
            WindowTvSource.FitToScreen(new Rectangle(-2000, 990, 800, 600), left, true),
            "partially off-screen window is clamped to the work area");
        Equal(new Rectangle(0, 0, 1280, 720),
            WindowTvSource.FitToScreen(new Rectangle(100, 100, 1920, 1080), new Rectangle(0, 0, 1280, 720), true),
            "oversized window is fitted");
        Equal(new Rectangle(100, 200, 700, 500),
            WindowTvSource.FitToScreen(Rectangle.Empty, new Rectangle(100, 200, 700, 500), false),
            "missing original geometry uses the available work area");
    }

    static void NativePlacement() {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        SettingsUi();
        var target = Screen.PrimaryScreen;
        var area = target.WorkingArea;
        var bounds = new Rectangle(area.Left + 70, area.Top + 70, Math.Min(400, area.Width - 140), Math.Min(300, area.Height - 140));

        using (var window = new TestWindow { Bounds = bounds }) {
            window.Show();
            var hwnd = window.Handle;
            var original = WindowRect(hwnd);
            var style = WindowMethods.GetWindowLong(hwnd, WindowMethods.WindowLong.Style);
            var exStyle = WindowMethods.GetWindowLong(hwnd, WindowMethods.WindowLong.ExStyle);
            var source = new WindowTvSource(new WindowHandle(hwnd), target);
            source.PlaceOnTv();
            Equal(true, source.RestorePlacement(), "disabled return restores placement");
            Equal(original, WindowRect(hwnd), "disabled return keeps the original position");
            Equal(style, WindowMethods.GetWindowLong(hwnd, WindowMethods.WindowLong.Style), "original style is restored");
            Equal(exStyle, WindowMethods.GetWindowLong(hwnd, WindowMethods.WindowLong.ExStyle), "original extended style is restored");
            Equal(false, source.RestorePlacement(target), "a source cannot be restored twice");
        }

        using (var window = new TestWindow { Bounds = bounds }) {
            window.Show();
            var hwnd = window.Handle;
            var original = WindowRect(hwnd);
            var source = new WindowTvSource(new WindowHandle(hwnd), target);
            source.PlaceOnTv();
            Equal(true, source.RestorePlacement(target), "enabled return succeeds");
            Equal(original, WindowRect(hwnd), "same-screen return keeps the original position");
        }

        using (var window = new TestWindow { Bounds = bounds }) {
            window.Show();
            var hwnd = window.Handle;
            TvModeMethods.ShowWindow(hwnd, TvModeMethods.SW_SHOWMINIMIZED);
            var source = new WindowTvSource(new WindowHandle(hwnd), target);
            source.PlaceOnTv();
            Equal(true, source.RestorePlacement(target), "minimized window returns");
            Equal(false, VirtualMouseMethods.IsIconic(hwnd), "returned minimized window is shown");
        }

        using (var window = new TestWindow { Bounds = bounds }) {
            window.Show();
            var hwnd = window.Handle;
            TvModeMethods.ShowWindow(hwnd, TvModeMethods.SW_SHOWMAXIMIZED);
            var source = new WindowTvSource(new WindowHandle(hwnd), target);
            source.PlaceOnTv();
            Equal(true, source.RestorePlacement(target), "maximized window returns");
            var placement = TvModeMethods.WindowPlacement.Create();
            Equal(true, TvModeMethods.GetWindowPlacement(hwnd, ref placement), "maximized placement is readable");
            Equal(TvModeMethods.SW_SHOWMAXIMIZED, placement.ShowCmd, "same-screen maximized window stays maximized");
        }

        using (var window = new TestWindow { Bounds = bounds }) {
            window.Show();
            var source = new WindowTvSource(new WindowHandle(window.Handle), target);
            source.PlaceOnTv();
            window.Close();
            Equal(false, source.RestorePlacement(target), "a closed source is skipped");
        }

        var tv = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName != target.DeviceName);
        if (tv != null) {
            var tvArea = tv.WorkingArea;
            var tvBounds = new Rectangle(tvArea.Left + 70, tvArea.Top + 70,
                Math.Min(400, tvArea.Width - 140), Math.Min(300, tvArea.Height - 140));
            using var window = new TestWindow { Bounds = tvBounds };
            window.Show();
            var hwnd = window.Handle;
            var original = WindowRect(hwnd);
            var source = new WindowTvSource(new WindowHandle(hwnd), tv);
            source.PlaceOnTv();
            Equal(true, source.RestorePlacement(target), "window from another screen returns");
            Equal(target.DeviceName, Screen.FromRectangle(WindowRect(hwnd)).DeviceName, "window is on the control screen");
            Equal(WindowTvSource.FitToScreen(original, target.WorkingArea, false), WindowRect(hwnd),
                "cross-screen return fits and centers the original window");
        }
    }

    static void SettingsUi() {
        bool previous = Settings.Default.ReturnWindowOnStop;
        try {
            Settings.Default.ReturnWindowOnStop = false;
            using var form = new SettingsForm();
            var checkbox = FindCheckbox(form, Strings.SettingsReturnWindowOnStop);
            Equal(false, checkbox.Checked, "settings checkbox reflects off");
            Equal(true, checkbox.MaximumSize.Width > 0, "settings checkbox supports wrapping");
            checkbox.Checked = true;
            Equal(true, Settings.Default.ReturnWindowOnStop, "toggling settings updates the live preference");
        }
        finally {
            Settings.Default.ReturnWindowOnStop = previous;
        }
    }

    static CheckBox FindCheckbox(Control parent, string text) {
        foreach (Control child in parent.Controls) {
            if (child is CheckBox checkbox && checkbox.Text == text)
                return checkbox;
            var match = FindCheckbox(child, text);
            if (match != null)
                return match;
        }
        return null;
    }

    static Rectangle WindowRect(IntPtr hwnd) {
        if (!WindowMethods.GetWindowRect(hwnd, out var rect))
            throw new InvalidOperationException("Could not read test window rectangle.");
        return rect.ToRectangle();
    }

    static void Equal<T>(T expected, T actual, string description) {
        if (!Equals(expected, actual))
            throw new InvalidOperationException($"{description}: expected {expected}, got {actual}.");
    }

    sealed class TestWindow : Form {
        public TestWindow() {
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            Opacity = 0;
        }

        protected override bool ShowWithoutActivation => true;
    }
}
