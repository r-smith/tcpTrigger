using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace tcpTrigger
{
    // The configuration settings, loaded from tcpTrigger.xml.
    internal static class Settings
    {
        internal const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

        // Full path of the configuration file that was loaded.
        public static string Path { get; internal set; }
        public static bool IsDetectTcpEnabled { get; internal set; }
        public static bool IsDetectUdpEnabled { get; internal set; }
        public static bool IsDetectIcmpEnabled { get; internal set; }

        // Applies TCP, ICMP and name poisoning detection to IPv6 too. UDP detection is IPv4 only. Enabled if missing from the config.
        public static bool IsDetectIPv6Enabled { get; internal set; }

        // Name poisoning: looks up a name that doesn't exist, and detects anything that answers.
        // The wait before each lookup is a random time between the min and max interval.
        public static bool IsDetectNamePoisoningEnabled { get; internal set; }
        public static string NamePoisoningLookupName { get; internal set; }
        public static int NamePoisoningMinIntervalMinutes { get; internal set; }
        public static int NamePoisoningMaxIntervalMinutes { get; internal set; }

        // Used when the config has no interval.
        internal const int DefaultNamePoisoningMinIntervalMinutes = 5;
        internal const int DefaultNamePoisoningMaxIntervalMinutes = 25;

        // The interval limits, the same as the GUI's. An interval outside them is moved inside them.
        internal const int MinNamePoisoningIntervalMinutes = 1;
        internal const int MaxNamePoisoningIntervalMinutes = 1440;

        // Legacy <monitoredPorts>, version 1.3.5 and earlier.
        public static HashSet<ushort> TcpPortsToMonitor { get; internal set; }
        public static string TcpPortsToInclude { get; internal set; }
        public static string TcpPortsToExclude { get; internal set; }
        public static HashSet<ushort> UdpPortsToMonitor { get; internal set; }
        public static string UdpPortsToInclude { get; internal set; }
        public static string UdpPortsToExclude { get; internal set; }

        // The number of ports in 0-65535. Used to show the legacy port settings in event 1010 only when configured.
        private const int AllPortsCount = 65536;

        public static HashSet<string> ExcludedNetworkInterfaces { get; internal set; } = new HashSet<string>();
        public static List<Notification> Notifications { get; internal set; } = new List<Notification>();
        public static List<IgnoreRule> IgnoreRules { get; internal set; } = new List<IgnoreRule>();

        // Loads all settings from the configuration file. Throws if the file is missing or can't be parsed.
        public static void Load()
        {
            ConfigReader.Load();
        }

        // Such as "1 minute" or "5 minutes".
        private static string GetMinutesText(int minutes)
        {
            return minutes == 1 ? "1 minute" : $"{minutes} minutes";
        }

        // Returns the settings as readable text for the event log.
        public static string DumpToString()
        {
            StringBuilder sb = new StringBuilder();

            // Append configuration path.
            sb.AppendLine("[Configuration file]");
            sb.AppendLine($"'{Path}'");

            // Append network interface exclusions.
            if (ExcludedNetworkInterfaces.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[Excluded network interfaces]");
                foreach (string guid in ExcludedNetworkInterfaces)
                {
                    sb.AppendLine("Do not monitor interface: " + guid);
                }
            }

            // Append monitoring configuration.
            sb.AppendLine();
            sb.AppendLine("[Detect]");
            sb.AppendLine("Detect incoming TCP: " + (IsDetectTcpEnabled ? "Enabled" : "Disabled"));
            // The legacy port settings are only shown when configured.
            if (IsDetectTcpEnabled && TcpPortsToMonitor.Count < AllPortsCount)
            {
                sb.AppendLine($"Including TCP port(s): {TcpPortsToInclude}");
                sb.AppendLine($"Excluding TCP port(s): {TcpPortsToExclude}");
            }
            sb.AppendLine("Detect incoming ICMP: " + (IsDetectIcmpEnabled ? "Enabled" : "Disabled"));
            sb.AppendLine("Detect incoming UDP: " + (IsDetectUdpEnabled ? "Enabled" : "Disabled"));
            if (IsDetectUdpEnabled && UdpPortsToMonitor.Count < AllPortsCount)
            {
                sb.AppendLine($"Including UDP port(s): {UdpPortsToInclude}");
                sb.AppendLine($"Excluding UDP port(s): {UdpPortsToExclude}");
            }
            if (IsDetectTcpEnabled || IsDetectIcmpEnabled || IsDetectNamePoisoningEnabled)
            {
                // Lists the enabled detections that also run over IPv6. UDP detection is IPv4 only.
                List<string> ipv6Detections = new List<string>();
                if (IsDetectTcpEnabled)
                {
                    ipv6Detections.Add("TCP");
                }
                if (IsDetectIcmpEnabled)
                {
                    ipv6Detections.Add("ICMP");
                }
                if (IsDetectNamePoisoningEnabled)
                {
                    ipv6Detections.Add("name poisoning");
                }
                string detections = ipv6Detections.Count == 1
                    ? ipv6Detections[0]
                    : string.Join(", ", ipv6Detections.GetRange(0, ipv6Detections.Count - 1)) + " and " + ipv6Detections[ipv6Detections.Count - 1];
                sb.AppendLine("Detect over IPv6: " + (IsDetectIPv6Enabled ? $"Enabled ({detections})" : "Disabled"));
            }
            sb.AppendLine("Detect name poisoning: " + (IsDetectNamePoisoningEnabled ? "Enabled" : "Disabled"));
            if (IsDetectNamePoisoningEnabled)
            {
                sb.AppendLine($"Lookup name: {NamePoisoningLookupName}");
                sb.AppendLine($"Lookup interval: every {NamePoisoningMinIntervalMinutes} to {NamePoisoningMaxIntervalMinutes} minutes, at random");
            }

            // Append notifications.
            sb.AppendLine();
            sb.AppendLine("[Notify]");
            if (Notifications.Count == 0)
            {
                sb.AppendLine("None");
            }
            // Sorted by name, like the GUI.
            foreach (Notification notification in Notifications.OrderBy(item => item.Name, StringComparer.CurrentCulture))
            {
                sb.AppendLine(string.IsNullOrEmpty(notification.Name) ? "Unnamed notification" : notification.Name);
                switch (notification)
                {
                    case NotificationLogFile logFile:
                        sb.AppendLine("  Type: Log file");
                        sb.AppendLine($"  Path: {logFile.Path}");
                        sb.AppendLine($"  Maximum size: {logFile.MaxSizeMB} MB");
                        sb.AppendLine($"  Rotations: {logFile.Rotations}");
                        break;
                    case NotificationCommand command:
                        sb.AppendLine("  Type: Command");
                        sb.AppendLine($"  Path: {command.Path}");
                        if (command.Frequency == CommandFrequency.GroupedBySource)
                        {
                            sb.AppendLine("  Run: Grouped by source IP");
                            sb.AppendLine($"  Rate limit: {GetMinutesText(command.RateLimitMinutes)}");
                            sb.AppendLine($"  Wait: {command.WaitSeconds} seconds");
                        }
                        else
                        {
                            sb.AppendLine("  Run: Every detection");
                        }
                        break;
                    case NotificationEmail email:
                        sb.AppendLine("  Type: Email");
                        if (email.SendMethod == EmailSendMethod.Microsoft365)
                        {
                            sb.AppendLine("  Send with: Microsoft 365");
                            sb.AppendLine($"  Tenant ID: {email.TenantId}");
                            sb.AppendLine($"  Client ID: {email.ClientId}");
                            if (email.AuthMethod == EmailAuthMethod.Certificate)
                            {
                                sb.AppendLine("  Sign in with: Certificate");
                                sb.AppendLine($"  Certificate thumbprint: {email.CertificateThumbprint}");
                            }
                            else
                            {
                                sb.AppendLine("  Sign in with: Client secret");
                                if (email.ClientSecretExpires.HasValue)
                                {
                                    sb.AppendLine($"  Client secret expires: {email.ClientSecretExpires.Value.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture)}");
                                }
                            }
                        }
                        else
                        {
                            sb.AppendLine("  Send with: SMTP server");
                            sb.AppendLine($"  Server: {email.SmtpServer}:{email.Port}");
                            sb.AppendLine($"  Security: {GetSecurityName(email.Security)}");
                            sb.AppendLine("  Authentication: " + (string.IsNullOrWhiteSpace(email.Username) ? "Disabled" : "Enabled"));
                        }
                        sb.AppendLine("  Recipients: " + string.Join(", ", email.Recipients));
                        sb.AppendLine($"  From: {email.FromAddress}");
                        sb.AppendLine($"  From display name: {email.FromDisplayName}");
                        sb.AppendLine($"  Subject: {email.Subject}");
                        sb.AppendLine($"  Rate limit: {GetMinutesText(email.RateLimitMinutes)}");
                        sb.AppendLine($"  Wait: {email.WaitSeconds} seconds");
                        break;
                    case NotificationSyslog syslog:
                        sb.AppendLine("  Type: Syslog");
                        sb.AppendLine($"  Server: {syslog.Server}:{syslog.Port}");
                        sb.AppendLine($"  Protocol: {syslog.Protocol.ToString().ToUpperInvariant()}");
                        sb.AppendLine($"  Facility: {syslog.Facility.ToString().ToLowerInvariant()}");
                        break;
                    case NotificationWebhook webhook:
                        sb.AppendLine("  Type: Webhook");
                        sb.AppendLine($"  Platform: {WebhookNotifier.GetPlatformName(webhook.Platform)}");
                        if (webhook.UsesBot)
                        {
                            sb.AppendLine("  Send with: Bot");
                        }
                        sb.AppendLine($"  Server: {WebhookNotifier.GetHost(WebhookNotifier.GetUrl(webhook))}");
                        if (webhook.Platform != WebhookPlatform.Custom)
                        {
                            sb.AppendLine($"  Title: {webhook.Title}");
                        }
                        sb.AppendLine($"  Rate limit: {GetMinutesText(webhook.RateLimitMinutes)}");
                        sb.AppendLine($"  Wait: {webhook.WaitSeconds} seconds");
                        break;
                }
            }

            // Append ignore rules.
            if (IgnoreRules.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[Ignore]");
                foreach (IgnoreRule rule in IgnoreRules.OrderBy(item => item.Name, StringComparer.CurrentCulture))
                {
                    sb.AppendLine(string.IsNullOrEmpty(rule.Name) ? "Unnamed rule" : rule.Name);
                    sb.AppendLine($"  Sources: {ListEntries(rule.Sources)}");
                    sb.AppendLine($"  Destinations: {ListEntries(rule.Destinations)}");
                    sb.AppendLine($"  Services: {ListEntries(rule.Services)}");
                    if (rule.ExpiresUtc.HasValue)
                    {
                        sb.AppendLine($"  Expires: {rule.ExpiresUtc.Value.ToLocalTime():yyyy-MM-dd HH:mm}");
                    }
                    if (rule.ScheduleDays != null)
                    {
                        sb.AppendLine($"  Active days: {rule.ScheduleDays}");
                        sb.AppendLine($"  Active hours: {rule.ScheduleHours}");
                    }
                }
            }

            return sb.ToString();
        }

        // Lists the first 5 entries, then the number of entries not shown.
        private static string ListEntries(List<string> entries)
        {
            const int MaxShown = 5;
            string shown = string.Join(", ", entries.Take(MaxShown));
            return entries.Count > MaxShown ? $"{shown} (+{entries.Count - MaxShown} more)" : shown;
        }

        // Returns the security setting's name, as the GUI shows it.
        private static string GetSecurityName(EmailSecurity security)
        {
            switch (security)
            {
                case EmailSecurity.StartTls:
                    return "STARTTLS";
                case EmailSecurity.Tls:
                    return "SSL/TLS";
                default:
                    return "None";
            }
        }
    }
}
