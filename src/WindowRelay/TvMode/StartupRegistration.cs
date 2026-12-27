using System;
using System.IO;
using Microsoft.Win32;

namespace OnTopReplica.TvMode {

    sealed class StartupRegistration {

        const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string ValueName = "WindowRelay";

        /// <summary>Passed by the Windows sign-in launch so the app starts in the tray without opening its window.</summary>
        public const string LaunchArgument = "--autostart";

        readonly RegistryKey _registry;
        readonly string _executablePath;

        internal enum State {
            Off,
            On,
            Blocked
        }

        public StartupRegistration() : this(Registry.CurrentUser, null) {
        }

        internal StartupRegistration(RegistryKey registry, string executablePath) {
            _registry = registry;
            _executablePath = executablePath;
        }

        public State Read() {
            using var runKey = _registry.OpenSubKey(RunKeyPath);
            if (runKey == null || !IsCurrentEntry(runKey, _executablePath ?? ExecutablePath()))
                return State.Off;

            using var approvedKey = _registry.OpenSubKey(ApprovedKeyPath);
            return ReadApproval(approvedKey);
        }

        public State SetEnabled(bool enabled) {
            string path = _executablePath ?? ExecutablePath();
            if (!enabled) {
                using var runKey = _registry.OpenSubKey(RunKeyPath, writable: true);
                if (IsCurrentEntry(runKey, path))
                    runKey.DeleteValue(ValueName, throwOnMissingValue: false);
                return State.Off;
            }

            string command = Command(path);
            if (command.Length > 260)
                throw new PathTooLongException("The Windows startup command exceeds 260 characters.");

            // Leave approval to Windows, but register the app so it can be enabled in Startup apps.
            using var approvedKey = _registry.OpenSubKey(ApprovedKeyPath);
            State state = ReadApproval(approvedKey);
            using var writableRunKey = _registry.CreateSubKey(RunKeyPath);
            if (writableRunKey == null)
                throw new IOException("Unable to open the Windows startup registry key.");
            writableRunKey.SetValue(ValueName, command, RegistryValueKind.String);
            return state;
        }

        /// <summary>
        /// Rewrites a registration made by an older version (no <see cref="LaunchArgument"/>),
        /// so sign-in launches stop opening the window. Approval state is keyed by name and is kept.
        /// </summary>
        public void UpgradeLegacyEntry() {
            string path = _executablePath ?? ExecutablePath();
            using var runKey = _registry.OpenSubKey(RunKeyPath, writable: true);
            if (string.Equals(runKey?.GetValue(ValueName) as string, Quote(path), StringComparison.OrdinalIgnoreCase))
                runKey.SetValue(ValueName, Command(path), RegistryValueKind.String);
        }

        public static bool IsStartupLaunch(string[] args) {
            return args != null && Array.Exists(args, a => string.Equals(a, LaunchArgument, StringComparison.OrdinalIgnoreCase));
        }

        static bool IsCurrentEntry(RegistryKey runKey, string path) {
            string value = runKey?.GetValue(ValueName) as string;
            return string.Equals(value, Command(path), StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, Quote(path), StringComparison.OrdinalIgnoreCase);
        }

        static string Command(string path) {
            return Quote(path) + " " + LaunchArgument;
        }

        static State ReadApproval(RegistryKey approvedKey) {
            object value = approvedKey?.GetValue(ValueName);
            if (value == null)
                return State.On;
            if (!(value is byte[] state) || state.Length == 0)
                throw new InvalidDataException("Invalid Windows startup approval state.");

            return state[0] switch {
                2 or 6 => State.On,
                3 or 7 => State.Blocked,
                _ => throw new InvalidDataException($"Unknown Windows startup approval state: {state[0]}.")
            };
        }

        static string ExecutablePath() {
            string path = Environment.ProcessPath;
            if (string.IsNullOrEmpty(path))
                throw new InvalidOperationException("Unable to determine the application executable.");

            if (string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase)) {
                path = Path.Combine(AppContext.BaseDirectory, "WindowRelay.exe");
                if (!File.Exists(path))
                    throw new FileNotFoundException("Run WindowRelay.exe directly to enable startup.", path);
            }
            return path;
        }

        static string Quote(string path) {
            return "\"" + path + "\"";
        }

    }

}
