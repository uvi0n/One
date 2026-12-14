using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

static class Program
{
    static bool IsParent(Process parent, string path)
    {
        using (var self = Process.GetCurrentProcess())
            return !parent.HasExited && parent.SessionId == self.SessionId &&
                String.Equals(parent.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase);
    }

    [STAThread]
    static int Main(string[] args)
    {
        try {
            int pid;
            if (args.Length < 2 || !Int32.TryParse(args[1], out pid) || pid <= 0) return 2;
            using (var parent = Process.GetProcessById(pid)) {
                if (args.Length == 5 && args[0] == "--restore-route")
                    return IsParent(parent, Application.ExecutablePath) ? EarLease.Watch(args) : 2;
                Guid nonce;
                long ticks;
                if (args.Length != 4 || args[0] != "--one-host" ||
                    !Int64.TryParse(args[2], out ticks) || !Guid.TryParseExact(args[3], "N", out nonce)) return 2;
                string dir = Path.GetDirectoryName(Application.ExecutablePath);
                string owner = Path.Combine(Path.GetDirectoryName(dir), "DynamicIsland.exe");
                if (!IsParent(parent, owner) || parent.StartTime.ToUniversalTime().Ticks != ticks) return 2;
                // The old standalone Mix uses this same lock. Never let both engines route audio.
                bool first;
                using (var mutex = new Mutex(true, @"Local\uvi0n.MixTray", out first)) {
                    if (!first) return 4;
                    EarLease.RestorePreviousRun();
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var form = new MixForm())
                    using (var context = new ApplicationContext())
                    using (var watchdog = new System.Windows.Forms.Timer {Interval=750}) {
                        var handle = form.Handle; // only for local IPC dispatch. Never show or register a tray icon.
                        // Keep the worker warm with its owning One process. Its audio scans still idle
                        // when no mixer page or routed stream needs them.
                        watchdog.Tick += (s,e) => { if (parent.HasExited) context.ExitThread(); };
                        using (var bridge = new OneMixBridge(form,nonce.ToString("N"))) {
                            watchdog.Start();
                            form.StartOneSavedRoutes();
                            Application.Run(context);
                        }
                        form.StopOneEngine();
                    }
                }
            }
            return 0;
        } catch { return 3; }
    }
}

sealed partial class MixForm {
    internal void StopOneEngine() { StopMirrors(); StopWinBoosts(); FlushSavedLevels(); }
}
