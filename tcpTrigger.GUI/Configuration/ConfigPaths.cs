using System;
using System.IO;

namespace tcpTrigger.GUI.Configuration
{
    // Locates the tcpTrigger.xml configuration file.
    internal static class ConfigPaths
    {
        public const string FileName = "tcpTrigger.xml";

        // In the executable's directory. Used if it exists.
        public static string LocalPath =>
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, FileName);

        // ProgramData\tcpTrigger. Holds the config folder and, by default, the log file.
        public static string ProgramDataFolder =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "tcpTrigger");

        // In ProgramData\tcpTrigger\config. Where a typical installation stores the configuration.
        public static string ProgramDataPath =>
            Path.Combine(ProgramDataFolder, "config", FileName);

        // Where version 1.3.5 and earlier stored the configuration. Any user can read that folder, so ConfigWriter
        // deletes this file once the configuration is saved to ProgramDataPath.
        public static string LegacyPath =>
            Path.Combine(ProgramDataFolder, FileName);

        // Where the configuration is saved. Returns LocalPath if that file exists, otherwise ProgramDataPath.
        // The returned file may not exist.
        public static string GetConfigPath()
        {
            return File.Exists(LocalPath) ? LocalPath : ProgramDataPath;
        }

        // Where the configuration is loaded from. The same as GetConfigPath, except it returns LegacyPath if only
        // that file exists. The returned file may not exist.
        public static string GetLoadPath()
        {
            string path = GetConfigPath();
            return File.Exists(path) || !File.Exists(LegacyPath) ? path : LegacyPath;
        }
    }
}
