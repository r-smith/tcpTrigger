using System;
using System.Globalization;
using Microsoft.Win32;

namespace tcpTrigger.GUI.Services
{
    // Per-user GUI preferences, stored in HKCU\SOFTWARE\tcpTrigger.
    // Setting a property changes the current session only. The Set* methods also save to the registry.
    internal static class UserPreferences
    {
        private const string KeyPath = @"SOFTWARE\tcpTrigger";
        private const string FullKeyPath = @"HKEY_CURRENT_USER\" + KeyPath;

        // Used on first run, and for any preference that hasn't been saved yet.
        private const bool DefaultExitToTray = true;
        private const bool DefaultMinimizeToTray = false;
        private const bool DefaultFocusOnUpdate = true;
        private const bool DefaultDetailedView = false;
        private const bool DefaultIgnoreCompactView = false;

        public static bool ExitToTray { get; set; } = DefaultExitToTray;
        public static bool MinimizeToTray { get; set; } = DefaultMinimizeToTray;
        public static bool FocusOnUpdate { get; set; } = DefaultFocusOnUpdate;
        public static bool DetailedView { get; set; } = DefaultDetailedView;
        public static bool IgnoreCompactView { get; set; } = DefaultIgnoreCompactView;
        public static bool LaunchAtLogon { get; set; } = false;
        public static int EventLogMaxDays { get; set; } = 0;
        public static string EventLogFromDate { get; set; } = string.Empty;

        // The time of the newest detection when the GUI last closed, in UTC, or null if it hasn't been saved yet.
        // Used to count the detections that arrived since then.
        public static DateTime? LastSeenDetection { get; set; }

        public static void Load()
        {
            // Stays false if the registry can't be read, so launch at sign-in is never turned back on by mistake.
            bool isFirstRun = false;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    isFirstRun = key == null || !ReadFlag(key, "FirstRunDone", false);

                    // The key doesn't exist until a preference is saved for the first time.
                    if (key != null)
                    {
                        FocusOnUpdate = ReadFlag(key, "FocusOnUpdate", DefaultFocusOnUpdate);
                        ExitToTray = ReadFlag(key, "ExitToTray", DefaultExitToTray);
                        MinimizeToTray = ReadFlag(key, "MinimizeToTray", DefaultMinimizeToTray);
                        DetailedView = ReadFlag(key, "DetailedView", DefaultDetailedView);
                        IgnoreCompactView = ReadFlag(key, "IgnoreCompactView", DefaultIgnoreCompactView);
                        EventLogMaxDays = key.GetValue("EventLog_MaxDays") is int maxDays ? maxDays : 0;
                        EventLogFromDate = key.GetValue("EventLog_FromDate") as string ?? string.Empty;
                        LastSeenDetection = ReadTime(key, "LastSeenDetection");
                    }
                }
            }
            catch
            {
                // The registry couldn't be read. Defaults are used.
            }

            if (!DateTime.TryParseExact(EventLogFromDate, "O", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                EventLogFromDate = string.Empty;
            }

            // Launch at sign-in is stored in the Run registry key, so it's read separately.
            // It's turned on the first time the GUI runs for this user. After that, only the user changes it.
            StartupEntry.ReplaceOldShortcut();
            try
            {
                if (isFirstRun)
                {
                    StartupEntry.Create();
                    WriteFlag("FirstRunDone", true);
                }
                LaunchAtLogon = StartupEntry.Exists();
            }
            catch
            {
                // The Run key couldn't be read. Launch at sign-in shows as off.
            }
        }

        public static void SetExitToTray(bool value)
        {
            ExitToTray = value;
            WriteFlag("ExitToTray", value);
        }

        public static void SetMinimizeToTray(bool value)
        {
            MinimizeToTray = value;
            WriteFlag("MinimizeToTray", value);
        }

        public static void SetFocusOnUpdate(bool value)
        {
            FocusOnUpdate = value;
            WriteFlag("FocusOnUpdate", value);
        }

        public static void SetDetailedView(bool value)
        {
            DetailedView = value;
            WriteFlag("DetailedView", value);
        }

        public static void SetIgnoreCompactView(bool value)
        {
            IgnoreCompactView = value;
            WriteFlag("IgnoreCompactView", value);
        }

        public static void SetLastSeenDetection(DateTime time)
        {
            LastSeenDetection = time.ToUniversalTime();
            try
            {
                Registry.SetValue(FullKeyPath, "LastSeenDetection", LastSeenDetection.Value.Ticks, RegistryValueKind.QWord);
            }
            catch
            {
                // Failed to store in the registry. The next start won't show a count, or shows an older one.
            }
        }

        // Returns defaultValue if the value is missing or isn't a DWORD.
        private static bool ReadFlag(RegistryKey key, string valueName, bool defaultValue)
        {
            return key.GetValue(valueName) is int value ? value != 0 : defaultValue;
        }

        // Reads a UTC time stored as ticks in a QWORD. Returns null if the value is missing or isn't a valid time.
        private static DateTime? ReadTime(RegistryKey key, string valueName)
        {
            if (key.GetValue(valueName) is long ticks && ticks >= DateTime.MinValue.Ticks && ticks <= DateTime.MaxValue.Ticks)
            {
                return new DateTime(ticks, DateTimeKind.Utc);
            }
            return null;
        }

        private static void WriteFlag(string valueName, bool value)
        {
            try
            {
                Registry.SetValue(FullKeyPath, valueName, value ? 1 : 0, RegistryValueKind.DWord);
            }
            catch
            {
                // Failed to store setting in registry. Setting is still applied to current instance of application.
            }
        }
    }
}
