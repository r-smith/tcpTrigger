using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace tcpTrigger
{
    // Reads tcpTrigger.xml into the Settings class.
    // Reads the current format, then the legacy format.
    internal static class ConfigReader
    {
        private const string AllPorts = "0-65535";

        // How earlier versions wrote "all ports". A config with this list now watches every port, including 0.
        private const string LegacyAllPorts = "1-65535";

        // A valid name poisoning lookup name, the same rule as the GUI's: a single label, such as FS-BACKUP02, of letters,
        // numbers, and hyphens. Up to 63 characters, not starting or ending with a hyphen.
        private static readonly Regex s_lookupNamePattern = new Regex("^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?$");

        // The XML node path currently being read from the configuration file.
        // Used to say which node caused an error when the file can't be parsed.
        private static string s_currentNode;

        // Reads the test email the GUI asks the service to send. It holds a Microsoft 365 notification's sign-in
        // settings and addresses, and the finished subject and body. Throws if the file can't be read.
        public static NotificationEmail ReadTestEmail(string path)
        {
            XmlDocument xd;
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                xd = LoadXml(stream);
            }

            XmlNode node = xd.SelectSingleNode("/" + ConfigNames.TestEmailRoot)
                ?? throw new FormatException($"'{path}' isn't a tcpTrigger test email file.");
            return new NotificationEmail
            {
                Name = "Test email",
                SendMethod = EmailSendMethod.Microsoft365,
                AuthMethod = EmailAuthMethod.Certificate,
                TenantId = ReadString(node, "tenantId"),
                ClientId = ReadString(node, "clientId"),
                CertificateThumbprint = ReadString(node, "certificateThumbprint")?.Trim(),
                FromAddress = ReadString(node, "fromAddress"),
                FromDisplayName = ReadString(node, "fromDisplayName"),
                Recipients = ReadList(node, "recipientList/address"),
                Subject = ReadString(node, "subject"),
                Body = ReadString(node, "body"),
            };
        }

        // Loads all settings from the configuration file. Throws if the file is missing or can't be parsed.
        // A missing or unreadable file throws its own exception (e.g. FileNotFoundException), not FileLoadException.
        public static void Load()
        {
            Settings.Path = ConfigPaths.GetConfigPath();

            if (!File.Exists(Settings.Path))
            {
                throw new FileNotFoundException(
                    "A configuration file for tcpTrigger could not be found. Use the tcpTrigger GUI to generate the file."
                    + $"{Environment.NewLine}{Environment.NewLine}"
                    + $"First path checked: '{ConfigPaths.LocalPath}'{Environment.NewLine}"
                    + $"Second path checked: '{ConfigPaths.ProgramDataPath}'{Environment.NewLine}"
                    + $"Third path checked: '{ConfigPaths.LegacyPath}'");
            }

            // Opened outside the try block below so file errors aren't reported as parse errors.
            using (FileStream stream = new FileStream(Settings.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                s_currentNode = string.Empty;
                try
                {
                    XmlDocument xd = LoadXml(stream);

                    ReadDetection(xd);
                    ReadNotifications(xd);
                    ReadIgnoreRules(xd);

                    ReadExcludedInterfaces(xd);

                    // Values from version 1.3.5 and earlier, if present, override the values above.
                    ReadLegacyEnabledComponents(xd);
                    ReadLegacyMonitoredPorts(xd);
                    ReadLegacyEndpointIgnoreList(xd);
                    ReadLegacyLogAction(xd);
                    ReadLegacyExecuteCommandAction(xd);
                    ReadLegacyEmailAction(xd);
                }
                catch (Exception ex)
                {
                    throw new FileLoadException(
                        $"Unable to parse the configuration file '{Settings.Path}'."
                        + $"{Environment.NewLine}{Environment.NewLine}"
                        + $"Error parsing XML node: '{s_currentNode}'."
                        + $"{Environment.NewLine}{Environment.NewLine}"
                        + ex.Message,
                        ex);
                }
            }
        }

        // ----- Current format -----

        // tcpTrigger/detection
        private static void ReadDetection(XmlDocument xd)
        {
            Settings.IsDetectIcmpEnabled = ReadBool(xd, ConfigNames.DetectionIcmp + "/enabled", false);
            Settings.IsDetectTcpEnabled = ReadBool(xd, ConfigNames.DetectionTcp + "/enabled", false);
            Settings.IsDetectUdpEnabled = ReadBool(xd, ConfigNames.DetectionUdp + "/enabled", false);
            Settings.IsDetectIPv6Enabled = ReadBool(xd, ConfigNames.DetectionIPv6 + "/enabled", true);

            // Name poisoning.
            Settings.NamePoisoningLookupName = ReadString(xd, ConfigNames.DetectionNamePoisoning + "/lookupName")?.Trim() ?? string.Empty;
            Settings.IsDetectNamePoisoningEnabled = ReadBool(xd, ConfigNames.DetectionNamePoisoning + "/enabled", false)
                && s_lookupNamePattern.IsMatch(Settings.NamePoisoningLookupName);
            Settings.NamePoisoningMinIntervalMinutes = LimitInterval(Settings.MinNamePoisoningIntervalMinutes,
                ReadInt(xd, ConfigNames.DetectionNamePoisoning + "/minIntervalMinutes", Settings.DefaultNamePoisoningMinIntervalMinutes));
            Settings.NamePoisoningMaxIntervalMinutes = LimitInterval(Settings.NamePoisoningMinIntervalMinutes,
                ReadInt(xd, ConfigNames.DetectionNamePoisoning + "/maxIntervalMinutes", Settings.DefaultNamePoisoningMaxIntervalMinutes));
        }

        // Returns minutes limited to between min and the longest name poisoning interval.
        private static int LimitInterval(int min, int minutes)
        {
            return Math.Min(Math.Max(minutes, min), Settings.MaxNamePoisoningIntervalMinutes);
        }

        // tcpTrigger/notifications
        private static void ReadNotifications(XmlDocument xd)
        {
            Settings.Notifications = new List<Notification>();
            foreach (XmlNode node in SelectNodes(xd, ConfigNames.Notifications))
            {
                // The service only uses enabled notifications.
                if (!ReadBool(node, "enabled", false))
                {
                    continue;
                }

                // Read the `type` attribute for each <notification> element and parse accordingly.
                switch (node.Attributes["type"]?.Value)
                {
                    case ConfigNames.NotificationTypeEmail:
                        Settings.Notifications.Add(new NotificationEmail
                        {
                            Name = ReadString(node, "name"),
                            SendMethod = ReadEmailSendMethod(node, "sendMethod"),
                            SmtpServer = ReadString(node, "server"),
                            Port = ReadInt(node, "port", 25),
                            Security = ReadEmailSecurity(node, "security"),
                            Username = ReadCredential(node, "username"),
                            Password = ReadCredential(node, "password"),
                            TenantId = ReadString(node, "tenantId"),
                            ClientId = ReadString(node, "clientId"),
                            AuthMethod = ReadEmailAuthMethod(node, "authMethod"),
                            ClientSecret = ReadCredential(node, "clientSecret"),
                            ClientSecretExpires = ReadDate(node, "clientSecretExpires"),
                            CertificateThumbprint = ReadString(node, "certificateThumbprint")?.Trim(),
                            Recipients = ReadList(node, "recipientList/address"),
                            FromAddress = ReadString(node, "fromAddress"),
                            FromDisplayName = ReadString(node, "fromDisplayName"),
                            Subject = ReadString(node, "subject"),
                            Body = ReadString(node, "body"),
                            NamePoisoningSubject = ReadString(node, "namePoisoning/subject"),
                            NamePoisoningBody = ReadString(node, "namePoisoning/body"),
                            // A value of 0 or less is treated as 1.
                            RateLimitMinutes = Math.Max(1, ReadInt(node, "rateLimitMinutes", NotificationEmail.DefaultRateLimitMinutes)),
                            WaitSeconds = Math.Max(1, ReadInt(node, "waitSeconds", NotificationEmail.DefaultWaitSeconds)),
                        });
                        break;
                    case ConfigNames.NotificationTypeLogFile:
                        Settings.Notifications.Add(new NotificationLogFile
                        {
                            Name = ReadString(node, "name"),
                            Path = ReadString(node, "path"),
                            // Values outside the allowed range are clamped to it.
                            MaxSizeMB = Math.Min(Math.Max(1, ReadInt(node, "maxSizeMB", NotificationLogFile.DefaultMaxSizeMB)), NotificationLogFile.MaxSizeMBLimit),
                            Rotations = Math.Min(Math.Max(1, ReadInt(node, "rotations", NotificationLogFile.DefaultRotations)), NotificationLogFile.RotationsLimit),
                        });
                        break;
                    case ConfigNames.NotificationTypeCommand:
                        Settings.Notifications.Add(new NotificationCommand
                        {
                            Name = ReadString(node, "name"),
                            Path = ReadString(node, "path"),
                            Arguments = ReadLines(node, "arguments"),
                            Frequency = ReadCommandFrequency(node, "frequency"),
                            RateLimitMinutes = Math.Max(1, ReadInt(node, "rateLimitMinutes", NotificationCommand.DefaultRateLimitMinutes)),
                            WaitSeconds = Math.Max(1, ReadInt(node, "waitSeconds", NotificationCommand.DefaultWaitSeconds)),
                        });
                        break;
                    case ConfigNames.NotificationTypeSyslog:
                        Settings.Notifications.Add(new NotificationSyslog
                        {
                            Name = ReadString(node, "name"),
                            Server = ReadString(node, "server"),
                            Port = ReadInt(node, "port", NotificationSyslog.DefaultPort),
                            Protocol = ReadSyslogProtocol(node, "protocol"),
                            Facility = ReadSyslogFacility(node, "facility"),
                        });
                        break;
                    case ConfigNames.NotificationTypeWebhook:
                        Settings.Notifications.Add(new NotificationWebhook
                        {
                            Name = ReadString(node, "name"),
                            Platform = ReadWebhookPlatform(node, "platform"),
                            SendMethod = ReadWebhookSendMethod(node, "sendMethod"),
                            Url = ReadCredential(node, "url"),
                            Token = ReadCredential(node, "token"),
                            ChannelId = ReadString(node, "channelId")?.Trim(),
                            Title = ReadString(node, "title"),
                            Message = ReadString(node, "message"),
                            Body = ReadString(node, "body"),
                            Headers = ReadHeaders(node, "headers/header"),
                            NamePoisoningTitle = ReadString(node, "namePoisoning/title"),
                            NamePoisoningMessage = ReadString(node, "namePoisoning/message"),
                            NamePoisoningBody = ReadString(node, "namePoisoning/body"),
                            // A value of 0 or less is treated as 1.
                            RateLimitMinutes = Math.Max(1, ReadInt(node, "rateLimitMinutes", NotificationWebhook.DefaultRateLimitMinutes)),
                            WaitSeconds = Math.Max(1, ReadInt(node, "waitSeconds", NotificationWebhook.DefaultWaitSeconds)),
                        });
                        break;
                    default:
                        break;
                }
            }
        }

        // tcpTrigger/ignoreRules
        // Each rule has a source list (IP addresses), a destination list (IP addresses), and a
        // service list (ports and protocols). Each list can be just "any". A rule can also have a
        // schedule: the days and hours it's active.
        private static void ReadIgnoreRules(XmlDocument xd)
        {
            Settings.IgnoreRules = new List<IgnoreRule>();
            foreach (XmlNode node in SelectNodes(xd, ConfigNames.IgnoreRules))
            {
                // The service only uses enabled rules.
                if (!ReadBool(node, "enabled", false))
                {
                    continue;
                }

                IgnoreRule rule = new IgnoreRule(
                    name: ReadString(node, "name"),
                    sources: ReadList(node, "sourceList/source"),
                    destinations: ReadList(node, "destinationList/destination"),
                    services: ReadList(node, "serviceList/service"),
                    expires: ReadString(node, "expires"),
                    scheduleDays: ReadString(node, "schedule/days"),
                    scheduleHours: ReadString(node, "schedule/hours"));

                // Rules that have already expired are skipped, without an event. The running service logs an event
                // only when it sees a rule expire.
                if (rule.IsExpired(DateTime.UtcNow))
                {
                    continue;
                }
                Settings.IgnoreRules.Add(rule);
            }
        }

        // tcpTrigger/networkInterfaceExcludeList
        // Same in the current and legacy formats.
        private static void ReadExcludedInterfaces(XmlDocument xd)
        {
            Settings.ExcludedNetworkInterfaces = new HashSet<string>(ReadList(xd, ConfigNames.NetworkInterfaceExcludeListDeviceGuid));
        }

        // ----- Legacy format: version 1.3.5 and earlier -----
        // Missing values keep what was read from the current format.

        // tcpTrigger/enabledComponents
        private static void ReadLegacyEnabledComponents(XmlDocument xd)
        {
            Settings.IsDetectIcmpEnabled = ReadBool(xd, ConfigNames.EnabledComponentsIcmp, Settings.IsDetectIcmpEnabled);
            Settings.IsDetectTcpEnabled = ReadBool(xd, ConfigNames.EnabledComponentsTcp, Settings.IsDetectTcpEnabled);
            Settings.IsDetectUdpEnabled = ReadBool(xd, ConfigNames.EnabledComponentsUdp, Settings.IsDetectUdpEnabled);
        }

        // tcpTrigger/monitoredPorts
        // Ports are only read for protocols that are enabled. Runs after ReadLegacyEnabledComponents.
        // An empty or missing include list means all ports.
        private static void ReadLegacyMonitoredPorts(XmlDocument xd)
        {
            if (Settings.IsDetectTcpEnabled)
            {
                Settings.TcpPortsToInclude = ReadString(xd, ConfigNames.MonitoredPortsTcpInclude);
                if (IsAllPorts(Settings.TcpPortsToInclude))
                {
                    Settings.TcpPortsToInclude = AllPorts;
                }
                HashSet<ushort> includePorts = ParsePorts(Settings.TcpPortsToInclude);

                Settings.TcpPortsToExclude = ReadString(xd, ConfigNames.MonitoredPortsTcpExclude);
                HashSet<ushort> excludePorts = ParsePorts(Settings.TcpPortsToExclude);

                // Final set contains all included ports except those excluded.
                includePorts.ExceptWith(excludePorts);
                Settings.TcpPortsToMonitor = includePorts;
            }
            if (Settings.IsDetectUdpEnabled)
            {
                Settings.UdpPortsToInclude = ReadString(xd, ConfigNames.MonitoredPortsUdpInclude);
                if (IsAllPorts(Settings.UdpPortsToInclude))
                {
                    Settings.UdpPortsToInclude = AllPorts;
                }
                HashSet<ushort> includePorts = ParsePorts(Settings.UdpPortsToInclude);

                Settings.UdpPortsToExclude = ReadString(xd, ConfigNames.MonitoredPortsUdpExclude);
                HashSet<ushort> excludePorts = ParsePorts(Settings.UdpPortsToExclude);

                // Final set contains all included ports except those excluded.
                includePorts.ExceptWith(excludePorts);
                Settings.UdpPortsToMonitor = includePorts;
            }
        }

        // tcpTrigger/endpointIgnoreList
        // Each entry becomes an ignore rule. The `port` attribute should be a single port number,
        // the string "icmp", or missing. A missing `port` attribute means all traffic from that address.
        private static void ReadLegacyEndpointIgnoreList(XmlDocument xd)
        {
            foreach (XmlNode node in SelectNodes(xd, ConfigNames.EndpointIgnoreListIpAddress))
            {
                if (!string.IsNullOrEmpty(node.InnerText))
                {
                    string portAttr = node.Attributes["port"]?.Value;

                    Settings.IgnoreRules.Add(new IgnoreRule(
                        name: node.Attributes["comment"]?.Value,
                        sources: new List<string> { node.InnerText },
                        destinations: new List<string> { "any" },
                        services: GetLegacyServices(portAttr)));
                }
            }
        }

        // Version 1.3.5 and earlier applied a port to both TCP and UDP.
        private static List<string> GetLegacyServices(string port)
        {
            if (string.IsNullOrEmpty(port))
            {
                return new List<string> { "any" };
            }
            if (port.Equals("icmp", StringComparison.OrdinalIgnoreCase))
            {
                return new List<string> { "icmp" };
            }
            return new List<string> { "tcp:" + port, "udp:" + port };
        }

        // tcpTrigger/enabledActions/log + tcpTrigger/actionSettings
        // Becomes a log file notification if the legacy <log> element is true.
        private static void ReadLegacyLogAction(XmlDocument xd)
        {
            if (ReadBool(xd, ConfigNames.EnabledActionsLog, false))
            {
                Settings.Notifications.Add(new NotificationLogFile
                {
                    Path = ReadString(xd, ConfigNames.ActionSettingsLogPath),
                });
            }
        }

        // tcpTrigger/enabledActions/executeCommand + tcpTrigger/actionSettings
        // Becomes a command notification if the legacy <executeCommand> element is true.
        private static void ReadLegacyExecuteCommandAction(XmlDocument xd)
        {
            if (ReadBool(xd, ConfigNames.EnabledActionsExecuteCommand, false))
            {
                Settings.Notifications.Add(new NotificationCommand
                {
                    Path = ReadString(xd, ConfigNames.ActionSettingsCommandPath),
                    Arguments = ReadString(xd, ConfigNames.ActionSettingsCommandArguments),
                });
            }
        }

        // Version 1.3.5 and earlier stored the email rate limit in seconds.
        // It's rounded up to whole minutes, with at least 1.
        private static int ReadLegacyRateLimitMinutes(XmlDocument xd)
        {
            int seconds = ReadInt(xd, ConfigNames.EmailOptionsRateLimitSeconds, NotificationEmail.DefaultRateLimitMinutes * 60);
            return Math.Max(1, (seconds + 59) / 60);
        }

        // tcpTrigger/enabledActions/emailNotification + tcpTrigger/email
        // Becomes an email notification if the legacy <emailNotification> element is true.
        private static void ReadLegacyEmailAction(XmlDocument xd)
        {
            if (ReadBool(xd, ConfigNames.EnabledActionsEmailNotification, false))
            {
                Settings.Notifications.Add(new NotificationEmail
                {
                    SmtpServer = ReadString(xd, ConfigNames.EmailServer),
                    Port = ReadInt(xd, ConfigNames.EmailPort, 25),
                    Security = ReadBool(xd, ConfigNames.EmailIsTlsEnabled, false) ? EmailSecurity.StartTls : EmailSecurity.None,
                    Username = ReadCredential(xd, ConfigNames.EmailUsername),
                    Password = ReadCredential(xd, ConfigNames.EmailPassword),
                    Recipients = ReadList(xd, ConfigNames.EmailRecipientListAddress),
                    FromAddress = ReadString(xd, ConfigNames.EmailSenderAddress),
                    FromDisplayName = ReadString(xd, ConfigNames.EmailSenderDisplayName),
                    Subject = ReadString(xd, ConfigNames.EmailMessageSubject),
                    Body = ReadString(xd, ConfigNames.EmailMessageBody),
                    // A value of 0 or less is treated as 1.
                    RateLimitMinutes = ReadLegacyRateLimitMinutes(xd),
                    WaitSeconds = Math.Max(1, ReadInt(xd, ConfigNames.EmailOptionsBufferSeconds, NotificationEmail.DefaultWaitSeconds)),
                });
            }
        }

        // ----- Read helpers -----

        // Loads the XML with DTDs turned off, as is safest for XML parsers. Uses XmlTextReader rather than
        // XmlReader.Create, which would change the line breaks in values.
        private static XmlDocument LoadXml(Stream stream)
        {
            XmlDocument xd = new XmlDocument();
            XmlTextReader reader = new XmlTextReader(stream)
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
            using (reader)
            {
                xd.Load(reader);
            }
            return xd;
        }

        // The read helpers below take the node to read from: the XmlDocument for an
        // absolute path ("/tcpTrigger/..."), or an element for a path relative to it ("enabled").

        // Returns the text of the XML node at path, or null if the node doesn't exist.
        private static string ReadString(XmlNode node, string path)
        {
            s_currentNode = GetNodePath(node, path);
            return node.SelectSingleNode(path)?.InnerText;
        }

        // Returns the text of the node at path as one line: each line trimmed, blank lines skipped, and the rest joined
        // with spaces. Used for text that can be written on separate lines to keep it readable, such as a command's
        // arguments. Returns null if the node doesn't exist.
        private static string ReadLines(XmlNode node, string path)
        {
            string text = ReadString(node, path);
            if (text == null)
            {
                return null;
            }

            List<string> lines = new List<string>();
            foreach (string line in text.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
            {
                string trimmed = line.Trim();
                if (trimmed.Length > 0)
                {
                    lines.Add(trimmed);
                }
            }
            return string.Join(" ", lines);
        }

        // Returns the node at path as a bool, or defaultValue if the node is missing or empty.
        private static bool ReadBool(XmlNode node, string path, bool defaultValue)
        {
            string text = ReadString(node, path);
            return string.IsNullOrWhiteSpace(text) ? defaultValue : bool.Parse(text);
        }

        // Returns the node at path as an int, or defaultValue if the node is missing or empty.
        private static int ReadInt(XmlNode node, string path, int defaultValue)
        {
            string text = ReadString(node, path);
            return string.IsNullOrWhiteSpace(text) ? defaultValue : int.Parse(text);
        }

        // Returns the node at path as a date, or null if the node is missing or empty.
        private static DateTime? ReadDate(XmlNode node, string path)
        {
            string text = ReadString(node, path);
            return string.IsNullOrWhiteSpace(text) ? (DateTime?)null : XmlConvert.ToDateTime(text.Trim(), ConfigNames.DateFormat);
        }

        // Returns the node at path as an email send method. A missing value is treated as SMTP.
        // Throws for an unknown value.
        private static EmailSendMethod ReadEmailSendMethod(XmlNode node, string path)
        {
            string text = ReadString(node, path);
            if (string.IsNullOrWhiteSpace(text) || string.Equals(text, ConfigNames.EmailSendMethodSmtp, StringComparison.OrdinalIgnoreCase))
            {
                return EmailSendMethod.Smtp;
            }
            if (string.Equals(text, ConfigNames.EmailSendMethodMicrosoft365, StringComparison.OrdinalIgnoreCase))
            {
                return EmailSendMethod.Microsoft365;
            }
            throw new FormatException(
                $"'{text}' isn't a valid way to send email. Use '{ConfigNames.EmailSendMethodSmtp}' or '{ConfigNames.EmailSendMethodMicrosoft365}'.");
        }

        // Returns how a Microsoft 365 email notification signs in. A client secret if the node is missing or empty.
        private static EmailAuthMethod ReadEmailAuthMethod(XmlNode node, string path)
        {
            string text = ReadString(node, path);
            if (string.IsNullOrWhiteSpace(text) || string.Equals(text, ConfigNames.EmailAuthMethodClientSecret, StringComparison.OrdinalIgnoreCase))
            {
                return EmailAuthMethod.ClientSecret;
            }
            if (string.Equals(text, ConfigNames.EmailAuthMethodCertificate, StringComparison.OrdinalIgnoreCase))
            {
                return EmailAuthMethod.Certificate;
            }
            throw new FormatException(
                $"'{text}' isn't a valid way to sign in to Microsoft 365. Use '{ConfigNames.EmailAuthMethodClientSecret}' or '{ConfigNames.EmailAuthMethodCertificate}'.");
        }

        // Returns the node at path as a webhook send method. A missing value is treated as a webhook URL.
        // Throws for an unknown value.
        private static WebhookSendMethod ReadWebhookSendMethod(XmlNode node, string path)
        {
            string text = ReadString(node, path)?.Trim();
            if (string.IsNullOrEmpty(text) || string.Equals(text, ConfigNames.WebhookSendMethodWebhook, StringComparison.OrdinalIgnoreCase))
            {
                return WebhookSendMethod.Webhook;
            }
            if (string.Equals(text, ConfigNames.WebhookSendMethodBot, StringComparison.OrdinalIgnoreCase))
            {
                return WebhookSendMethod.Bot;
            }
            throw new FormatException(
                $"'{text}' isn't a valid way to send a webhook notification. Use '{ConfigNames.WebhookSendMethodWebhook}' or '{ConfigNames.WebhookSendMethodBot}'.");
        }

        // Returns the node at path as how often a command runs. A missing value means every detection.
        // Throws for an unknown value.
        private static CommandFrequency ReadCommandFrequency(XmlNode node, string path)
        {
            string text = ReadString(node, path)?.Trim();
            if (string.IsNullOrEmpty(text) || string.Equals(text, ConfigNames.CommandFrequencyEveryDetection, StringComparison.OrdinalIgnoreCase))
            {
                return CommandFrequency.EveryDetection;
            }
            if (string.Equals(text, ConfigNames.CommandFrequencyGroupedBySource, StringComparison.OrdinalIgnoreCase))
            {
                return CommandFrequency.GroupedBySource;
            }
            throw new FormatException(
                $"'{text}' isn't a valid frequency for a command notification. Use '{ConfigNames.CommandFrequencyEveryDetection}' or '{ConfigNames.CommandFrequencyGroupedBySource}'.");
        }

        // Returns the node at path as a syslog protocol. A missing value means UDP.
        private static SyslogProtocol ReadSyslogProtocol(XmlNode node, string path)
        {
            string text = ReadString(node, path)?.Trim();
            if (string.IsNullOrEmpty(text) || string.Equals(text, ConfigNames.SyslogProtocolUdp, StringComparison.OrdinalIgnoreCase))
            {
                return SyslogProtocol.Udp;
            }
            if (string.Equals(text, ConfigNames.SyslogProtocolTcp, StringComparison.OrdinalIgnoreCase))
            {
                return SyslogProtocol.Tcp;
            }
            if (string.Equals(text, ConfigNames.SyslogProtocolTls, StringComparison.OrdinalIgnoreCase))
            {
                return SyslogProtocol.Tls;
            }
            throw new FormatException(
                $"'{text}' isn't a valid syslog protocol. Use '{ConfigNames.SyslogProtocolUdp}', '{ConfigNames.SyslogProtocolTcp}', "
                + $"or '{ConfigNames.SyslogProtocolTls}'.");
        }

        // Returns the node at path as a syslog facility. A missing value means local0.
        private static SyslogFacility ReadSyslogFacility(XmlNode node, string path)
        {
            string text = ReadString(node, path)?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return SyslogFacility.Local0;
            }

            // Only names are accepted. Enum.TryParse would also accept a number, such as "16".
            if (char.IsLetter(text[0]) && Enum.TryParse(text, true, out SyslogFacility facility))
            {
                return facility;
            }
            throw new FormatException(
                $"'{text}' isn't a valid syslog facility. Use local0 to local7, auth, authpriv, daemon, or user.");
        }

        // Returns the node at path as a webhook platform. Throws for a missing or unknown value.
        private static WebhookPlatform ReadWebhookPlatform(XmlNode node, string path)
        {
            string text = ReadString(node, path)?.Trim();
            switch (text?.ToLowerInvariant())
            {
                case ConfigNames.WebhookPlatformMicrosoftTeams:
                    return WebhookPlatform.MicrosoftTeams;
                case ConfigNames.WebhookPlatformSlack:
                    return WebhookPlatform.Slack;
                case ConfigNames.WebhookPlatformDiscord:
                    return WebhookPlatform.Discord;
                case ConfigNames.WebhookPlatformGoogleChat:
                    return WebhookPlatform.GoogleChat;
                case ConfigNames.WebhookPlatformNtfy:
                    return WebhookPlatform.Ntfy;
                case ConfigNames.WebhookPlatformWebex:
                    return WebhookPlatform.Webex;
                case ConfigNames.WebhookPlatformCustom:
                    return WebhookPlatform.Custom;
            }

            const string validValues = "'teams', 'slack', 'discord', 'googlechat', 'ntfy', 'webex', or 'custom'";
            throw new FormatException(string.IsNullOrEmpty(text)
                ? $"A webhook notification needs a platform. Use {validValues}."
                : $"'{text}' isn't a valid webhook platform. Use {validValues}.");
        }

        // Returns the node at path as an email security setting. A missing or unknown value is treated as none.
        private static EmailSecurity ReadEmailSecurity(XmlNode node, string path)
        {
            string text = ReadString(node, path);
            if (string.Equals(text, ConfigNames.EmailSecurityStartTls, StringComparison.OrdinalIgnoreCase))
            {
                return EmailSecurity.StartTls;
            }
            if (string.Equals(text, ConfigNames.EmailSecurityTls, StringComparison.OrdinalIgnoreCase))
            {
                return EmailSecurity.Tls;
            }
            return EmailSecurity.None;
        }

        // Returns the text of the node at path, decrypting it if the node has encrypted="true".
        // Returns null if the node is missing or empty.
        private static string ReadCredential(XmlNode node, string path)
        {
            s_currentNode = GetNodePath(node, path);
            XmlNode credentialNode = node.SelectSingleNode(path);
            if (credentialNode == null || string.IsNullOrEmpty(credentialNode.InnerText))
            {
                return null;
            }

            return credentialNode.Attributes["encrypted"]?.InnerText == "true"
                ? StringCipher.Decrypt(credentialNode.InnerText)
                : credentialNode.InnerText;
        }

        // Reads a Custom webhook's headers. Values are decrypted if they're encrypted. Headers without a name are skipped.
        private static List<KeyValuePair<string, string>> ReadHeaders(XmlNode node, string path)
        {
            List<KeyValuePair<string, string>> headers = new List<KeyValuePair<string, string>>();
            foreach (XmlNode header in SelectNodes(node, path))
            {
                string name = header.Attributes["name"]?.InnerText;
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                string value = header.Attributes["encrypted"]?.InnerText == "true"
                    ? StringCipher.Decrypt(header.InnerText)
                    : header.InnerText;
                headers.Add(new KeyValuePair<string, string>(name.Trim(), value));
            }
            return headers;
        }

        // Returns the text of every XML node at path, skipping empty ones.
        private static List<string> ReadList(XmlNode node, string path)
        {
            List<string> values = new List<string>();
            foreach (XmlNode item in SelectNodes(node, path))
            {
                if (!string.IsNullOrEmpty(item.InnerText))
                {
                    values.Add(item.InnerText);
                }
            }
            return values;
        }

        // Returns every XML node at path. The list is empty if there are none.
        private static XmlNodeList SelectNodes(XmlNode node, string path)
        {
            s_currentNode = GetNodePath(node, path);
            return node.SelectNodes(path);
        }

        // Returns the full path of the node being read, for error messages.
        // For a relative path, adds the element's own path in front,
        // e.g. "/tcpTrigger/notificationRules/notification/enabled".
        private static string GetNodePath(XmlNode node, string path)
        {
            if (!(node is XmlElement))
            {
                return path;
            }

            string elementPath = string.Empty;
            for (XmlNode n = node; n is XmlElement; n = n.ParentNode)
            {
                elementPath = "/" + n.Name + elementPath;
            }
            return elementPath + "/" + path;
        }

        // Returns true if a legacy include list means all ports: empty, or the "all ports" that earlier versions wrote.
        private static bool IsAllPorts(string portList)
        {
            return string.IsNullOrWhiteSpace(portList) || portList.Trim() == LegacyAllPorts;
        }

        // Parses a comma-separated list of ports and port ranges, such as "22,80,8000-8100".
        // Returns an empty set if the list is null or empty.
        private static HashSet<ushort> ParsePorts(string portList)
        {
            HashSet<ushort> ports = new HashSet<ushort>();
            if (string.IsNullOrWhiteSpace(portList))
            {
                return ports;
            }

            foreach (string part in portList.Split(','))
            {
                string[] range = part.Split('-');
                ushort start = ushort.Parse(range[0]);
                ushort end = ushort.Parse(range[range.Length - 1]);
                if (start > end)
                {
                    throw new FormatException($"Port range '{part.Trim()}' has its start after its end.");
                }

                // Use an int counter (a ushort would wrap from 65535 back to 0).
                for (int port = start; port <= end; port++)
                {
                    ports.Add((ushort)port);
                }
            }
            return ports;
        }
    }
}
