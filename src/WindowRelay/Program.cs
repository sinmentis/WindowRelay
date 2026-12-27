using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using OnTopReplica.Properties;

namespace OnTopReplica {
    
    static class Program {

        public static PlatformSupport Platform { get; private set; }

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static int Main(string[] args) {
            //Started by Chrome/Edge as the browser extension's native messaging host: no UI at all
            if (TvMode.TabAudioHost.IsHostLaunch(args))
                return TvMode.TabAudioHost.Run();

            Run(args);
            return 0;
        }

        static void Run(string[] args) {
            try {
                AppPaths.SetupPaths();
            }
            catch (Exception ex) {
                MessageBox.Show(string.Format("Unable to setup application folders: {0}", ex), "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            Log.Write("Launching WindowRelay v.{0}", Application.ProductVersion);

            //Hook fatal abort handler
            AppDomain.CurrentDomain.UnhandledException += new UnhandledExceptionEventHandler(CurrentDomain_UnhandledException);

            //Initialize and check for platform support
            Platform = PlatformSupport.Create();
            if (!Platform.CheckCompatibility())
                return;
            Platform.PreHandleFormInit();

            Log.Write("Platform support initialized");

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            //Update settings if needed
            if (Settings.Default.MustUpdate) {
                Settings.Default.Upgrade();
                Settings.Default.MustUpdate = false;
            }

            //Load language
            Localization.Initialize(Settings.Default.Language);

            //After an in-app update: wait for the old version to exit and remove its files
            TvMode.Updater.FinishPendingUpdate(args);

            //One instance per session: a second launch just brings up the running window
            if (!TvMode.SingleInstance.TryClaim()) {
                Log.Write("Already running: showing the existing window");
                TvMode.SingleInstance.SignalRunningInstance();
                return;
            }

            //Undo TV mode state left behind by a session that did not exit cleanly
            TvMode.CursorHider.RestoreIfLeftHidden();
            TvMode.AudioRouter.RestorePending();
            TvMode.TabAudioRegistration.Register();
            Application.ApplicationExit += (s, e) => TvMode.CursorHider.Show();

            try {
                new TvMode.StartupRegistration().UpgradeLegacyEntry();
            }
            catch (Exception ex) {
                Log.WriteException("Unable to upgrade the Windows startup entry", ex);
            }

            //Started at Windows sign-in: stay in the tray until the user opens the remote
            bool showRemote = !TvMode.StartupRegistration.IsStartupLaunch(args);
            using (var app = new TvMode.TrayApp(showRemote)) {
                Log.Write("Entering application loop");
                Application.Run(app);
            }
            TvMode.TabAudioBridge.Shutdown();
            TvMode.SingleInstance.Release();

            Log.Write("Persisting settings");
            Settings.Default.Save();

            Log.Write("Shutting down WindowRelay");
        }

        static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e) {
            //Never leave the user without a cursor or with the cursor clipped
            try {
                TvMode.CursorHider.Show();
                Native.TvModeMethods.ReleaseCursorClip();
            }
            catch (Exception) {
            }

            Log.WriteException("Unhandled exception", e.ExceptionObject as Exception);

            string path = AppPaths.GenerateCrashDumpPath();

            using (var s = new FileStream(path, FileMode.Create)) {
                using (var sw = new StreamWriter(s)) {
                    sw.WriteLine("WindowRelay Dump file");
                    sw.WriteLine("This file has been created because WindowRelay crashed.");
                    sw.WriteLine("Please report it at https://github.com/sinmentis/WindowRelay/issues to help fix the bug that caused the crash.");
                    sw.WriteLine();

                    sw.WriteLine("Last exception:");
                    sw.WriteLine(e.ExceptionObject.ToString());
                    sw.WriteLine();

                    sw.WriteLine("Last log entries:");
                    foreach (var logEntry in Log.Queue) {
                        sw.WriteLine(logEntry);
                    }
                    sw.WriteLine();

                    sw.WriteLine("WindowRelay v.{0}", Application.ProductVersion);
                    sw.WriteLine("OS: {0}", Environment.OSVersion.ToString());
                    sw.WriteLine(".NET: {0}", Environment.Version.ToString());
                    sw.WriteLine("DWM: {0}", WindowsFormsAero.OsSupport.IsCompositionEnabled);
                    sw.WriteLine("Launch command: {0}", Environment.CommandLine);
                    sw.WriteLine("UTC time: {0} {1}", DateTime.UtcNow.ToShortDateString(), DateTime.UtcNow.ToShortTimeString());
                }
            }
        }

    }
}
