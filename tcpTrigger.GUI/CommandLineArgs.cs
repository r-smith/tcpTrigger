namespace tcpTrigger.GUI
{
    // Command line arguments the application understands.
    // The service and settings helper arguments are used when the GUI relaunches itself
    // elevated (see ElevatedCommand). That copy does the one task and exits with
    // one of the exit codes below instead of showing a window.
    internal static class CommandLineArgs
    {
        public const string StartService = "--start-service";
        public const string StopService = "--stop-service";
        public const string SettingsHelper = "--settings-helper"; // Followed by the pipe name, GUI process ID, and user SID.
        public const string CreateCertificate = "--create-certificate"; // Followed by the base64 name, years, and serial.
        public const string Minimized = "--minimized";
        public const string Exit = "--exit"; // Asks the running copy to exit. The installer uses it before an uninstall.

        public const int ExitSuccess = 0;
        public const int ExitFailure = 1;
        public const int ExitNotElevated = 2;
        public const int ExitUnknownCommand = 3;
    }
}
