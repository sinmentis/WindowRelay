using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;
using OnTopReplica;
using OnTopReplica.Native;
using OnTopReplica.Properties;
using OnTopReplica.TvMode;

static class Program {

    const string StartupRunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string StartupApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    const string StartupPath = @"C:\Program Files\WindowRelay\WindowRelay.exe";
    const string StartupCommand = @"""C:\Program Files\WindowRelay\WindowRelay.exe"" --autostart";

    [STAThread]
    static int Main(string[] args) {
        try {
            SettingsDefaults();
            WindowGeometry();
            StartupRegistrationRoundTrip();
            UpdatePastAnInUseBackup();
            FailedUpdatePreservesPendingBackups();
            TabAudioCaptureShortcut();
            if (args.Contains("--native"))
                NativePlacement();
            if (args.Contains("--cast-fullscreen"))
                CastFullscreen();
            Console.WriteLine("WindowRelay tests passed.");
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

    static void TabAudioCaptureShortcut() {
        var ready = new TabAudioBridge.BrowserStatus { Shortcut = "Ctrl+Shift+U", DevicesVisible = true, Known = true };
        Equal("Ctrl+Shift+U", RemoteForm.CaptureShortcut(ready, "Alt+Shift+Y"), "a connected extension's current shortcut is pressed");
        Equal(null, RemoteForm.CaptureShortcut(new TabAudioBridge.BrowserStatus { Shortcut = "Ctrl+Shift+U", DevicesVisible = true, Capturing = true }, null),
            "nothing is pressed while the tab is already sent");
        Equal("Ctrl+Shift+U", RemoteForm.CaptureShortcut(new TabAudioBridge.BrowserStatus { Shortcut = "Ctrl+Shift+U", DevicesVisible = false }, "Alt+Shift+Y"),
            "an output permission hint must not prevent the extension from trying the actual TV output");
        Equal(null, RemoteForm.CaptureShortcut(new TabAudioBridge.BrowserStatus { Shortcut = "", DevicesVisible = true }, "Alt+Shift+Y"),
            "a connected extension with no shortcut does not fall back to a stale binding");
        Equal("Alt+Shift+Y", RemoteForm.CaptureShortcut(null, "Alt+Shift+Y"),
            "a disconnected extension seen earlier is woken up with its last shortcut");
        Equal(null, RemoteForm.CaptureShortcut(null, null), "an extension never seen is not pressed blindly");
        Equal(null, RemoteForm.CaptureShortcut(null, ""), "an extension without a shortcut cannot be woken up");
    }

    static void StartupRegistrationRoundTrip() {
        const string other = @"""C:\Portable\WindowRelay.exe""";
        WithTestStartupRegistry((registry, startup) => {
            Equal(StartupRegistration.State.Off, startup.Read(), "startup defaults to off");
            startup.SetEnabled(true);
            using var run = registry.OpenSubKey(StartupRunKey, writable: true);
            Equal(StartupCommand, run.GetValue("WindowRelay") as string, "startup registers the quoted desktop command");
            Equal(StartupRegistration.State.On, startup.Read(), "enabled state persists in Windows");
            startup.SetEnabled(false);
            Equal(null, run.GetValue("WindowRelay"), "turning startup off removes the command");

            run.SetValue("WindowRelay", other);
            Equal(StartupRegistration.State.Off, startup.Read(), "a different copy is not enabled");
            startup.SetEnabled(false);
            Equal(other, run.GetValue("WindowRelay") as string, "turning startup off leaves a different copy alone");
            startup.UpgradeLegacyEntry();
            Equal(other, run.GetValue("WindowRelay") as string, "upgrading leaves a different copy alone");

            const string legacy = @"""C:\Program Files\WindowRelay\WindowRelay.exe""";
            run.SetValue("WindowRelay", legacy);
            Equal(StartupRegistration.State.On, startup.Read(), "a registration from an older version counts as enabled");
            startup.UpgradeLegacyEntry();
            Equal(StartupCommand, run.GetValue("WindowRelay") as string, "an older registration is upgraded to start in the tray");
            Equal(true, StartupRegistration.IsStartupLaunch(new[] { "--AutoStart" }), "the sign-in launch is recognized");
            Equal(false, StartupRegistration.IsStartupLaunch(Array.Empty<string>()), "a normal launch shows the window");
            startup.SetEnabled(false);

            using var approval = registry.CreateSubKey(StartupApprovalKey);
            byte[] blocked = { 3, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 };
            approval.SetValue("WindowRelay", blocked);
            Equal(StartupRegistration.State.Blocked, startup.SetEnabled(true), "Windows can block an enable request");
            Equal(StartupCommand, run.GetValue("WindowRelay") as string, "the current copy is listed in Windows Startup apps");
            Equal(true, blocked.SequenceEqual((byte[])approval.GetValue("WindowRelay")), "enabling in-app does not override Windows approval");
            Equal(StartupRegistration.State.Blocked, startup.Read(), "reopening the settings still reports blocked");
            approval.SetValue("WindowRelay", new byte[] { 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
            Equal(StartupRegistration.State.On, startup.Read(), "Windows can approve the existing registration");
        });
    }

    static void WithTestStartupRegistry(Action<RegistryKey, StartupRegistration> test) {
        string testKey = $@"Software\WindowRelay.Tests.Startup.{Guid.NewGuid():N}";
        try {
            using var registry = Registry.CurrentUser.CreateSubKey(testKey);
            test(registry, new StartupRegistration(registry, StartupPath));
        }
        finally {
            Registry.CurrentUser.DeleteSubKeyTree(testKey, throwOnMissingSubKey: false);
        }
    }

    static void UpdatePastAnInUseBackup() {
        var root = Directory.CreateTempSubdirectory("WindowRelay.Tests.Update.");
        try {
            string target = root.CreateSubdirectory("installed").FullName;
            string staging = root.CreateSubdirectory("staging").FullName;
            string exe = Path.Combine(target, "WindowRelay.exe");
            string previousBackup = exe + ".old";
            File.WriteAllText(exe, "installed version");
            File.WriteAllText(previousBackup, "older version");
            string list = Path.Combine(target, "WindowRelay.update-cleanup");
            File.WriteAllLines(list, new[] { previousBackup });
            File.WriteAllText(Path.Combine(staging, "WindowRelay.exe"), "new version");

            using (File.Open(previousBackup, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                Updater.SwapFiles(staging, target);
                Equal("new version", File.ReadAllText(exe), "an earlier backup in use does not prevent the update");
                Updater.CleanupBackups(target);
                Equal(true, File.Exists(previousBackup), "the previous process keeps its backup");
                Equal(1, Directory.GetFiles(target, "*.old").Length, "the newer backup is cleaned up separately");
                Equal(true, File.Exists(list), "cleanup is still pending for the locked backup");
            }

            Updater.CleanupBackups(target);
            Equal(false, File.Exists(previousBackup), "a later launch removes the old backup after it is released");
            Equal(false, File.Exists(list), "cleanup finishes once all backups are gone");
        }
        finally {
            root.Delete(recursive: true);
        }
    }

    static void FailedUpdatePreservesPendingBackups() {
        var root = Directory.CreateTempSubdirectory("WindowRelay.Tests.Rollback.");
        try {
            string target = root.CreateSubdirectory("installed").FullName;
            string staging = root.CreateSubdirectory("staging").FullName;
            string exe = Path.Combine(target, "WindowRelay.exe");
            string previousBackup = exe + ".old";
            string list = Path.Combine(target, "WindowRelay.update-cleanup");
            File.WriteAllText(exe, "installed version");
            File.WriteAllText(previousBackup, "older version");
            File.WriteAllLines(list, new[] { previousBackup });
            File.WriteAllText(Path.Combine(staging, "WindowRelay.exe"), "new version");
            File.WriteAllText(Path.Combine(staging, "new-file.txt"), "added file");

            using (File.Open(list, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                try {
                    Updater.SwapFiles(staging, target);
                    throw new InvalidOperationException("Replacing a locked cleanup list should fail.");
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) {
                    Equal("installed version", File.ReadAllText(exe), "failed updates restore the original file");
                    Equal(false, File.Exists(Path.Combine(target, "new-file.txt")), "failed updates remove new files");
                    Equal(previousBackup, File.ReadAllLines(list).Single(), "failed updates preserve the previous cleanup list");
                    Equal("older version", File.ReadAllText(previousBackup), "failed updates preserve the previous backup");
                    Equal(3, Directory.GetFiles(target).Length, "rollback leaves no new backups or temporary files");
                }
            }
        }
        finally {
            root.Delete(recursive: true);
        }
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
        HotKeyUnbindingUi();
        AboutSupportUi();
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

    static void CastFullscreen() {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        var pc = Screen.PrimaryScreen;
        var tv = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName != pc.DeviceName)
            ?? throw new InvalidOperationException("The cast fullscreen test needs two displays.");
        var original = new Rectangle(pc.Bounds.Left + 70, pc.Bounds.Top + 70, 400, 300);
        using var remote = new TestWindow { Bounds = original };
        using var mirror = new TvMirror();
        using var window = new TestWindow { Bounds = original };
        remote.Controls.Add(mirror);
        remote.Show();
        window.Show();
        using var session = new TvSession(new WindowHandle(window.Handle), tv, remote, mirror);
        session.Start(null);
        Equal(tv.Bounds, WindowRect(window.Handle), "the cast starts on the target");

        // Model a player applying its own fullscreen placement to the original PC monitor.
        window.Bounds = pc.Bounds;
        Equal(pc.Bounds, WindowRect(window.Handle), "the player moved fullscreen to the PC monitor");
        PumpCastTimer();
        Equal(tv.Bounds, WindowRect(window.Handle), "fullscreen stays on the cast target");

        window.Bounds = original;
        PumpCastTimer();
        Equal(tv.Bounds, WindowRect(window.Handle), "leaving fullscreen cannot return the cast to the PC monitor");

        var onTarget = new Rectangle(tv.Bounds.Left + 70, tv.Bounds.Top + 70, 400, 300);
        window.Bounds = onTarget;
        PumpCastTimer();
        Equal(onTarget, WindowRect(window.Handle), "the session leaves on-target playback alone");

        session.Stop();
        Equal(original, WindowRect(window.Handle), "stopping the cast restores the original window");
    }

    static void PumpCastTimer() {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < 800) {
            Application.DoEvents();
            System.Threading.Thread.Sleep(10);
        }
    }

    static void SettingsUi() {
        bool previous = Settings.Default.ReturnWindowOnStop;
        try {
            Settings.Default.ReturnWindowOnStop = false;
            using var form = new SettingsForm();
            var checkbox = FindControl<CheckBox>(form, Strings.SettingsReturnWindowOnStop);
            Equal(false, checkbox.Checked, "settings checkbox reflects off");
            Equal(true, checkbox.MaximumSize.Width > 0, "settings checkbox supports wrapping");
            checkbox.Checked = true;
            Equal(true, Settings.Default.ReturnWindowOnStop, "toggling settings updates the live preference");
        }
        finally {
            Settings.Default.ReturnWindowOnStop = previous;
        }
        WithTestStartupRegistry((registry, startup) => {
            using var form = new SettingsForm(startup) { Opacity = 0 };
            form.Show();
            var checkbox = FindControl<CheckBox>(form, Strings.SettingsAutoStart);
            Equal(true, checkbox?.Enabled, "the startup toggle is available");
            Equal(false, checkbox.Checked, "startup toggle reflects missing registration");
            checkbox.Checked = true;
            using var run = registry.OpenSubKey(StartupRunKey);
            Equal(StartupCommand, run.GetValue("WindowRelay") as string, "the toggle writes the startup command");
            checkbox.Checked = false;
            Equal(null, run.GetValue("WindowRelay"), "the toggle removes the startup command");

            using var approval = registry.CreateSubKey(StartupApprovalKey);
            approval.SetValue("WindowRelay", new byte[] { 3, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0 });
            checkbox.Checked = true;
            Equal(false, checkbox.Checked, "the toggle does not stay on when Windows blocks startup");
            Equal(StartupRegistration.State.Blocked, startup.Read(), "the startup entry can be enabled in Windows");
            form.Close();
        });
    }

    static void HotKeyUnbindingUi() {
        const string remoteBinding = "[CTRL]+[SHIFT]+F11";
        const string pipBinding = "[CTRL]+[SHIFT]+F10";
        var settings = Settings.Default;
        var originalRemote = settings.HotKeyShowHide;
        var originalPip = settings.HotKeyCloneCurrent;
        try {
            settings.HotKeyShowHide = remoteBinding;
            settings.HotKeyCloneCurrent = pipBinding;
            WithTestStartupRegistry((_, startup) => {
                using var form = new SettingsForm(startup) { Opacity = 0 };
                form.Show();
                var remote = FindControl<HotKeyTextBox>(form, remoteBinding);
                var pip = FindControl<HotKeyTextBox>(form, pipBinding);
                var unbindRemote = FindControl<Button>(remote.Parent, Strings.SettingsHotKeyUnbind);
                var unbindPip = FindControl<Button>(pip.Parent, Strings.SettingsHotKeyUnbind);
                Equal(true, unbindRemote?.CanSelect, "the remote shortcut has a keyboard-accessible unbind button");
                Equal(true, unbindPip?.CanSelect, "the picture-in-picture shortcut can be unbound separately");

                unbindRemote.PerformClick();
                Equal(string.Empty, form.RemoteHotKey, "unbinding clears the value, not just its display");
                Equal(pipBinding, form.PipHotKey, "unbinding one shortcut leaves the other intact");
                Equal(Strings.SettingsHotKeyUnbound, remote.Text, "the field shows its unbound state");
                Equal(false, unbindRemote.Enabled, "the unbind action is unavailable when already unbound");

                const uint wmKeyUp = 0x0101;
                MessagingMethods.SendMessage(remote.Handle, wmKeyUp, (IntPtr)Keys.Tab, IntPtr.Zero);
                Equal(string.Empty, form.RemoteHotKey, "tab navigation does not bind Tab to an empty field");
                MessagingMethods.SendMessage(remote.Handle, wmKeyUp, (IntPtr)Keys.F9, IntPtr.Zero);
                Equal(true, form.RemoteHotKey.EndsWith("F9", StringComparison.Ordinal), "an unbound field accepts a replacement");
                Equal(true, unbindRemote.Enabled, "the replacement can be unbound");
                MessagingMethods.SendMessage(remote.Handle, wmKeyUp, (IntPtr)Keys.Back, IntPtr.Zero);
                Equal(string.Empty, form.RemoteHotKey, "Backspace still clears the shortcut");
                unbindPip.PerformClick();

                using var stream = new MemoryStream();
                var serializer = new DataContractJsonSerializer(typeof(SettingsData));
                serializer.WriteObject(stream, new SettingsData {
                    HotKeyShowHide = form.RemoteHotKey,
                    HotKeyCloneCurrent = form.PipHotKey
                });
                stream.Position = 0;
                var reloaded = (SettingsData)serializer.ReadObject(stream);
                Equal(string.Empty, reloaded.HotKeyShowHide, "the remote shortcut stays unbound when settings are reloaded");
                Equal(string.Empty, reloaded.HotKeyCloneCurrent, "the picture-in-picture shortcut stays unbound when settings are reloaded");
                form.Close();
            });
        }
        finally {
            settings.HotKeyShowHide = originalRemote;
            settings.HotKeyCloneCurrent = originalPip;
        }
    }

    static void AboutSupportUi() {
        var previousCulture = Strings.Culture;
        try {
            foreach (var culture in new[] { "en-US", "zh-CN", "de-DE" }) {
                Strings.Culture = CultureInfo.GetCultureInfo(culture);
                string opened = null;
                using var form = new AboutForm(url => opened = url) { Opacity = 0 };
                form.Show();
                Equal(null, opened, "opening About does not open Ko-fi");
                var button = FindControl<Button>(form, Strings.AboutSupportButton);
                Equal(true, button?.CanSelect, $"the {culture} support action is keyboard accessible");
                Equal(false, button == form.AcceptButton, "the support action is not the default dialog action");
                var bounds = form.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                Equal(true, form.ClientRectangle.Contains(bounds), $"the {culture} support action fits in About");
                button.PerformClick();
                Equal("https://ko-fi.com/sinmentis", opened, "the About support action opens the README's Ko-fi page");
                form.Close();
            }
        }
        finally {
            Strings.Culture = previousCulture;
        }
    }

    static T FindControl<T>(Control parent, string text) where T : Control {
        foreach (Control child in parent.Controls) {
            if (child is T control && control.Text == text)
                return control;
            var match = FindControl<T>(child, text);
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
