using System;
using System.IO;

namespace tcpTrigger
{
    // Locates the tcpTrigger.xml configuration file.
    internal static class ConfigPaths
    {
        public const string FileName = "tcpTrigger.xml";

        // A test email the GUI asks the service to send, in the same folder as the configuration. The GUI writes it
        // and deletes it afterward. Must match ConfigPaths.TestEmailFileName in the GUI.
        public const string TestEmailFileName = "tcpTrigger-test.xml";

        // In the executable's directory. Used if it exists.
        public static string LocalPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

        // ProgramData\tcpTrigger. Holds the config folder and, by default, the log file.
        public static string ProgramDataFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "tcpTrigger");

        // In ProgramData\tcpTrigger\config. Where a typical installation stores the configuration.
        public static string ProgramDataPath =>
            Path.Combine(ProgramDataFolder, "config", FileName);

        // Where version 1.3.5 and earlier stored the configuration. Read if it's the only file. The GUI deletes it
        // once it saves to ProgramDataPath.
        public static string LegacyPath =>
            Path.Combine(ProgramDataFolder, FileName);

        // Returns LocalPath if that file exists, then ProgramDataPath if it exists, then LegacyPath if it exists.
        // Otherwise returns ProgramDataPath, which doesn't exist.
        public static string GetConfigPath()
        {
            if (File.Exists(LocalPath))
            {
                return LocalPath;
            }
            return File.Exists(ProgramDataPath) || !File.Exists(LegacyPath) ? ProgramDataPath : LegacyPath;
        }
    }
}
