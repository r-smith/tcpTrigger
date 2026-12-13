using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using tcpTrigger.GUI.Interop;
using tcpTrigger.GUI.Services;

namespace tcpTrigger.GUI
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            // If this is an elevated copy launched for an administrator task, run the task and exit.
            string[] args = Environment.GetCommandLineArgs();
            if (args.Length > 1 && IsAdministratorTask(args[1]))
            {
                Environment.Exit(RunAdministratorTask(args));
            }

            // The installer asks the running copy to close before an uninstall. Doesn't start the app.
            if (args.Length > 1 && args[1] == CommandLineArgs.Exit)
            {
                ExitRunningCopy();
                return;
            }

            // Allow one instance per user.
            using (Mutex mutex = new Mutex(true, GetMutexName(), out bool createdNew))
            {
                if (createdNew)
                {
                    App app = new App();
                    app.InitializeComponent();
                    app.Run();
                    mutex.ReleaseMutex();
                }
                else
                {
                    // Application already running. Ask the running instance to show its window.
                    WindowInterop.BroadcastShowMainWindow();
                }
            }
        }

        // How long --exit waits for the other copies to exit.
        private const int ExitWaitMilliseconds = 10000;

        // Asks the running copy to exit, then waits for every other copy of this program to exit. That includes an
        // elevated settings helper, which exits once the running copy is gone. An uninstall can then remove the files
        // without anything holding them open. Copies that don't exit in time, such as another user's, are left alone.
        private static void ExitRunningCopy()
        {
            WindowInterop.BroadcastExit();

            Stopwatch elapsed = Stopwatch.StartNew();
            using (Process current = Process.GetCurrentProcess())
            {
                foreach (Process process in Process.GetProcessesByName(current.ProcessName))
                {
                    using (process)
                    {
                        if (process.Id == current.Id)
                        {
                            continue;
                        }

                        int remaining = Math.Max(0, ExitWaitMilliseconds - (int)elapsed.ElapsedMilliseconds);
                        try
                        {
                            process.WaitForExit(remaining);
                        }
                        catch (Exception ex) when (ex is InvalidOperationException || ex is Win32Exception)
                        {
                            // It already exited, or this copy isn't allowed to wait on it.
                        }
                    }
                }
            }
        }

        // True if the argument is one of the tasks that RunAdministratorTask runs.
        private static bool IsAdministratorTask(string arg)
        {
            return arg == CommandLineArgs.StartService
                || arg == CommandLineArgs.StopService
                || arg == CommandLineArgs.SettingsHelper
                || arg == CommandLineArgs.CreateCertificate;
        }

        // Runs the administrator task in args[1]. Returns an exit code, which the GUI checks.
        private static int RunAdministratorTask(string[] args)
        {
            if (!IsElevated())
            {
                return CommandLineArgs.ExitNotElevated;
            }

            switch (args[1])
            {
                case CommandLineArgs.StartService:
                    return ToExitCode(TcpTriggerService.Start());
                case CommandLineArgs.StopService:
                    return ToExitCode(TcpTriggerService.Stop());
                case CommandLineArgs.SettingsHelper:
                    return args.Length > 4 && int.TryParse(args[3], out int guiProcessId)
                        ? SettingsHelper.Run(args[2], guiProcessId, args[4])
                        : CommandLineArgs.ExitFailure;
                case CommandLineArgs.CreateCertificate:
                    return args.Length > 4
                        ? CertificateCreator.RunElevated(args[2], args[3], args[4])
                        : CommandLineArgs.ExitFailure;
                default:
                    return CommandLineArgs.ExitUnknownCommand;
            }
        }

        // True if this process is running with administrator rights. An administrator
        // account that hasn't been elevated by UAC returns false.
        internal static bool IsElevated()
        {
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        private static int ToExitCode(bool succeeded)
        {
            return succeeded ? CommandLineArgs.ExitSuccess : CommandLineArgs.ExitFailure;
        }

        private static string GetMutexName()
        {
            string sanitizedUsername = new string(Environment.UserName.Where(char.IsLetterOrDigit).ToArray());
            sanitizedUsername = sanitizedUsername.Substring(0, Math.Min(100, sanitizedUsername.Length));
            return "tcpTrigger:" + sanitizedUsername + ":{65DF4C9E-2994-455A-9A79-6E0B8A8A670E}";
        }
    }
}
