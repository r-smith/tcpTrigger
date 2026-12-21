using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using tcpTrigger.GUI.Models;

namespace tcpTrigger.GUI.Configuration
{
    // In-memory copy of the tcpTrigger service configuration (tcpTrigger.xml).
    // Use ConfigReader to load it and ConfigWriter to save it.
    public class ServiceConfig
    {
        // Detect
        public bool IsDetectTcpEnabled { get; set; }
        public bool IsDetectUdpEnabled { get; set; }
        public bool IsDetectIcmpEnabled { get; set; }

        // Applies TCP, ICMP and name poisoning detection to IPv6 too. There's no option for it in the GUI: it's only
        // set in the config file, and it's read and written back so saving keeps the file's value.
        public bool IsDetectIPv6Enabled { get; set; } = true;

        // Name poisoning: looks up a name that doesn't exist, and detects anything that answers.
        // The wait before each lookup is a random time between the min and max interval.
        public bool IsDetectNamePoisoningEnabled { get; set; }
        public string NamePoisoningLookupName { get; set; } = string.Empty;
        public int NamePoisoningMinIntervalMinutes { get; set; } = DefaultNamePoisoningMinIntervalMinutes;
        public int NamePoisoningMaxIntervalMinutes { get; set; } = DefaultNamePoisoningMaxIntervalMinutes;

        // Used when the config has no interval.
        public const int DefaultNamePoisoningMinIntervalMinutes = 5;
        public const int DefaultNamePoisoningMaxIntervalMinutes = 25;

        // Notify
        public ObservableCollection<Notification> Notifications { get; } = new ObservableCollection<Notification>();

        // Ignore
        public ObservableCollection<IgnoreRule> IgnoreRules { get; } = new ObservableCollection<IgnoreRule>();

        // Devices
        public HashSet<string> ExcludedNetworkInterfaces { get; } = new HashSet<string>();

        // Set by ConfigReader when the file had legacy port lists converted to ignore rules.
        public bool HasConvertedPortLists { get; set; }

        // Settings for a new installation, used when there's no configuration file:
        // detect TCP (all ports) and ICMP, and log detections to a file in ProgramData.
        public static ServiceConfig CreateDefault()
        {
            ServiceConfig config = new ServiceConfig
            {
                IsDetectTcpEnabled = true,
                IsDetectIcmpEnabled = true
            };
            config.Notifications.Add(new NotificationLogFile
            {
                IsEnabled = true,
                Path = Path.Combine(ConfigPaths.ProgramDataFolder, "tcpTrigger.log")
            });
            return config;
        }
    }
}
