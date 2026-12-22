using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Configuration
{
    // Reads tcpTrigger.xml into a ServiceConfig.
    // Reads the current format, then the legacy format. The GUI always saves in the
    // current format, so saving once migrates a legacy file.
    internal static class ConfigReader
    {
        // The XML node path currently being read from the configuration file.
        // Used to say which node caused an error when the file can't be parsed.
        private static string s_currentNode;

        // Loads all settings from the configuration file at path. Throws if the file is missing or can't be parsed.
        // A missing or unreadable file throws its own exception (e.g. FileNotFoundException), not FileLoadException.
        public static ServiceConfig Load(string path)
        {
            // Opened here, outside Load(stream), so file errors aren't reported as parse errors.
            using (FileStream stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                return Load(stream, path);
            }
        }

        // Loads all settings from a configuration file's contents. Used when the contents don't come straight from the
        // file, such as from the settings helper. `path` names the file in the error message. Throws FileLoadException if
        // the contents can't be parsed.
        public static ServiceConfig Load(Stream stream, string path)
        {
            ServiceConfig config = new ServiceConfig();
            s_currentNode = string.Empty;
            try
            {
                XmlDocument xd = LoadXml(stream);

                ReadDetection(xd, config);
                ReadNotifications(xd, config);
                ReadIgnoreRules(xd, config);

                ReadExcludedInterfaces(xd, config);

                // Values from version 1.3.5 and earlier, if present, override the values above.
                ReadLegacyEnabledComponents(xd, config);
                ReadLegacyMonitoredPorts(xd, config);
                ReadLegacyEndpointIgnoreList(xd, config);
                ReadLegacyLogAction(xd, config);
                ReadLegacyExecuteCommandAction(xd, config);
                ReadLegacyEmailAction(xd, config);
            }
            catch (Exception ex)
            {
                throw new FileLoadException(
                    $"Unable to parse the configuration file '{path}'."
                    + $"{Environment.NewLine}{Environment.NewLine}"
                    + $"Error parsing XML node: '{s_currentNode}'."
                    + $"{Environment.NewLine}{Environment.NewLine}"
                    + ex.Message,
                    ex);
            }

            return config;
        }

        // ----- Current format -----

        // tcpTrigger/detection
        private static void ReadDetection(XmlDocument xd, ServiceConfig config)
        {
            config.IsDetectIcmpEnabled = ReadBool(xd, ConfigNames.DetectionIcmp + "/enabled", false);
            config.IsDetectTcpEnabled = ReadBool(xd, ConfigNames.DetectionTcp + "/enabled", false);
            config.IsDetectUdpEnabled = ReadBool(xd, ConfigNames.DetectionUdp + "/enabled", false);
            config.IsDetectIPv6Enabled = ReadBool(xd, ConfigNames.DetectionIPv6 + "/enabled", true);

            // Name poisoning.
            config.NamePoisoningLookupName = ReadString(xd, ConfigNames.DetectionNamePoisoning + "/lookupName")?.Trim() ?? string.Empty;
            config.IsDetectNamePoisoningEnabled = ReadBool(xd, ConfigNames.DetectionNamePoisoning + "/enabled", false)
                && NamePoisoningInput.IsValidLookupName(config.NamePoisoningLookupName);
            config.NamePoisoningMinIntervalMinutes = LimitInterval(NamePoisoningInput.MinIntervalMinutes,
                ReadInt(xd, ConfigNames.DetectionNamePoisoning + "/minIntervalMinutes", ServiceConfig.DefaultNamePoisoningMinIntervalMinutes));
            config.NamePoisoningMaxIntervalMinutes = LimitInterval(config.NamePoisoningMinIntervalMinutes,
                ReadInt(xd, ConfigNames.DetectionNamePoisoning + "/maxIntervalMinutes", ServiceConfig.DefaultNamePoisoningMaxIntervalMinutes));
        }

        // Returns minutes limited to between min and the longest name poisoning interval.
        private static int LimitInterval(int min, int minutes)
        {
            return Math.Min(Math.Max(minutes, min), NamePoisoningInput.MaxIntervalMinutes);
        }

        // tcpTrigger/notifications
        private static void ReadNotifications(XmlDocument xd, ServiceConfig config)
        {
            foreach (XmlNode node in SelectNodes(xd, ConfigNames.Notifications))
            {
                // Read the `type` attribute for each <notification> element and parse accordingly.
                switch (node.Attributes["type"]?.Value)
                {
                    case ConfigNames.NotificationTypeLogFile:
                        config.Notifications.Add(new NotificationLogFile
                        {
                            IsEnabled = ReadBool(node, "enabled", false),
                            Name = ReadString(node, "name"),
                            Path = ReadString(node, "path"),
                            // Values outside the allowed range are clamped to it, as the service does.
                            MaxSizeMB = Math.Min(Math.Max(LogFileInput.MinSizeMB, ReadInt(node, "maxSizeMB", NotificationLogFile.DefaultMaxSizeMB)), LogFileInput.MaxSizeMBLimit),
                            Rotations = Math.Min(Math.Max(LogFileInput.MinRotations, ReadInt(node, "rotations", NotificationLogFile.DefaultRotations)), LogFileInput.MaxRotations),
                        });
                        break;
                    case ConfigNames.NotificationTypeCommand:
                        config.Notifications.Add(new NotificationCommand
                        {
                            IsEnabled = ReadBool(node, "enabled", false),
                            Name = ReadString(node, "name"),
                            Path = ReadString(node, "path"),
                            Arguments = ReadString(node, "arguments"),
                            Frequency = ReadCommandFrequency(node, "frequency"),
                            // A value of 0 or less is treated as 1.
                            RateLimitMinutes = Math.Max(1, ReadInt(node, "rateLimitMinutes", NotificationCommand.DefaultRateLimitMinutes)),
                            WaitSeconds = Math.Max(1, ReadInt(node, "waitSeconds", NotificationCommand.DefaultWaitSeconds)),
                        });
                        break;
                    case ConfigNames.NotificationTypeEmail:
                        config.Notifications.Add(new NotificationEmail
                        {
                            IsEnabled = ReadBool(node, "enabled", false),
                            Name = ReadString(node, "name"),
                            SendMethod = ReadEmailSendMethod(node, "sendMethod"),
                            SmtpServer = ReadString(node, "server"),
                            Port = ReadString(node, "port"),
                            Security = ReadEmailSecurity(node, "security"),
                            Username = ReadCredential(node, "username"),
                            Password = ReadCredential(node, "password"),
                            TenantId = ReadString(node, "tenantId"),
                            ClientId = ReadString(node, "clientId"),
                            AuthMethod = ReadEmailAuthMethod(node, "authMethod"),
                            CertificateThumbprint = ReadString(node, "certificateThumbprint")?.Trim(),
                            ClientSecret = ReadCredential(node, "clientSecret"),
                            ClientSecretExpires = ReadDate(node, "clientSecretExpires"),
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
                    case ConfigNames.NotificationTypeSyslog:
                        config.Notifications.Add(new NotificationSyslog
                        {
                            IsEnabled = ReadBool(node, "enabled", false),
                            Name = ReadString(node, "name"),
                            Server = ReadString(node, "server"),
                            Port = ReadString(node, "port") ?? NotificationSyslog.DefaultPort,
                            Protocol = ReadSyslogProtocol(node, "protocol"),
                            Facility = ReadSyslogFacility(node, "facility"),
                        });
                        break;
                    case ConfigNames.NotificationTypeWebhook:
                        config.Notifications.Add(new NotificationWebhook
                        {
                            IsEnabled = ReadBool(node, "enabled", false),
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
        // service list (ports and protocols). Each list can be just "any".
        private static void ReadIgnoreRules(XmlDocument xd, ServiceConfig config)
        {
            foreach (XmlNode node in SelectNodes(xd, ConfigNames.IgnoreRules))
            {
                config.IgnoreRules.Add(ReadIgnoreRule(node));
            }
        }

        // Reads one <rule> element. Also used to import ignore rules.
        public static IgnoreRule ReadIgnoreRule(XmlNode node)
        {
            IgnoreRule rule = new IgnoreRule
            {
                IsEnabled = ReadBool(node, "enabled", false),
                Name = ReadString(node, "name"),
                Sources = ReadList(node, "sourceList/source"),
                Destinations = ReadList(node, "destinationList/destination"),
                Services = ReadList(node, "serviceList/service"),
            };
            if (DateTime.TryParse(ReadString(node, "created"), out DateTime created))
            {
                rule.Created = created;
            }
            if (DateTime.TryParse(ReadString(node, "modified"), out DateTime modified))
            {
                rule.Modified = modified;
            }
            // An expiry that can't be read counts as already passed, so the rule shows as expired and stays off until a
            // new expiry is picked. The service doesn't use the rule either.
            string expiresText = ReadString(node, "expires");
            if (DateTime.TryParse(expiresText, out DateTime expires))
            {
                rule.Expires = expires;
            }
            else if (!string.IsNullOrWhiteSpace(expiresText))
            {
                rule.Expires = DateTime.Now;
            }
            rule.ScheduleDays = ReadString(node, "schedule/days");
            rule.ScheduleHours = ReadString(node, "schedule/hours");

            // Line breaks can come back as "\r\n" or "\n", depending on how the XML was read (the config file or pasted
            // rules). Turn either into Windows line breaks for the notes box.
            string notes = ReadString(node, "notes");
            if (notes != null)
            {
                rule.Notes = notes.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
            }
            return rule;
        }

        // tcpTrigger/networkInterfaceExcludeList
        // Same in the current and legacy formats.
        private static void ReadExcludedInterfaces(XmlDocument xd, ServiceConfig config)
        {
            config.ExcludedNetworkInterfaces.UnionWith(ReadList(xd, ConfigNames.NetworkInterfaceExcludeListDeviceGuid));
        }

        // ----- Legacy format: version 1.3.5 and earlier -----
        // Missing values keep what was read from the current format.

        // tcpTrigger/enabledComponents
        private static void ReadLegacyEnabledComponents(XmlDocument xd, ServiceConfig config)
        {
            config.IsDetectIcmpEnabled = ReadBool(xd, ConfigNames.EnabledComponentsIcmp, config.IsDetectIcmpEnabled);
            config.IsDetectTcpEnabled = ReadBool(xd, ConfigNames.EnabledComponentsTcp, config.IsDetectTcpEnabled);
            config.IsDetectUdpEnabled = ReadBool(xd, ConfigNames.EnabledComponentsUdp, config.IsDetectUdpEnabled);
        }

        // tcpTrigger/monitoredPorts
        // Each port list is converted to an ignore rule. Runs after ReadLegacyEnabledComponents.
        private static void ReadLegacyMonitoredPorts(XmlDocument xd, ServiceConfig config)
        {
            if (config.IsDetectTcpEnabled)
            {
                string include = ReadString(xd, ConfigNames.MonitoredPortsTcpInclude);
                string exclude = ReadString(xd, ConfigNames.MonitoredPortsTcpExclude);
                AddConvertedRule(config, PortListConversion.ToIgnoreRule("tcp", include, exclude));
            }
            if (config.IsDetectUdpEnabled)
            {
                string include = ReadString(xd, ConfigNames.MonitoredPortsUdpInclude);
                string exclude = ReadString(xd, ConfigNames.MonitoredPortsUdpExclude);
                AddConvertedRule(config, PortListConversion.ToIgnoreRule("udp", include, exclude));
            }
        }

        // ToIgnoreRule returns null when the lists left out no ports.
        private static void AddConvertedRule(ServiceConfig config, IgnoreRule rule)
        {
            if (rule != null)
            {
                config.IgnoreRules.Add(rule);
                config.HasConvertedPortLists = true;
            }
        }

        // tcpTrigger/endpointIgnoreList
        // Each entry becomes an ignore rule. The `port` attribute should be a single port number,
        // the string "icmp", or missing. A missing `port` attribute means any destination.
        private static void ReadLegacyEndpointIgnoreList(XmlDocument xd, ServiceConfig config)
        {
            foreach (XmlNode node in SelectNodes(xd, ConfigNames.EndpointIgnoreListIpAddress))
            {
                if (!string.IsNullOrEmpty(node.InnerText))
                {
                    string portAttr = node.Attributes["port"]?.Value;
                    string comment = node.Attributes["comment"]?.Value;

                    config.IgnoreRules.Add(new IgnoreRule
                    {
                        IsEnabled = true,
                        Name = string.IsNullOrWhiteSpace(comment) ? GetLegacyRuleName(node.InnerText, portAttr) : comment,
                        Sources = new List<string> { node.InnerText },
                        Services = GetLegacyServices(portAttr),
                    });
                }
            }
        }

        // Names were optional in version 1.3.5 and earlier. Rules without one are named after what they ignore, such as
        // "Ignore 10.0.0.5", "Ignore 10.0.0.5 port 443", or "Ignore 10.0.0.5 ICMP".
        private static string GetLegacyRuleName(string address, string port)
        {
            string name = "Ignore " + address;
            if (string.IsNullOrEmpty(port))
            {
                return name;
            }
            return port.Equals("icmp", StringComparison.OrdinalIgnoreCase) ? name + " ICMP" : name + " port " + port;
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
        // Only added if the legacy <log> element exists.
        private static void ReadLegacyLogAction(XmlDocument xd, ServiceConfig config)
        {
            if (ReadString(xd, ConfigNames.EnabledActionsLog) == null)
            {
                return;
            }

            config.Notifications.Add(new NotificationLogFile
            {
                IsEnabled = ReadBool(xd, ConfigNames.EnabledActionsLog, false),
                Path = ReadString(xd, ConfigNames.ActionSettingsLogPath),
            });
        }

        // tcpTrigger/enabledActions/executeCommand + tcpTrigger/actionSettings
        // Only added if the legacy <executeCommand> element exists.
        private static void ReadLegacyExecuteCommandAction(XmlDocument xd, ServiceConfig config)
        {
            if (ReadString(xd, ConfigNames.EnabledActionsExecuteCommand) == null)
            {
                return;
            }

            config.Notifications.Add(new NotificationCommand
            {
                IsEnabled = ReadBool(xd, ConfigNames.EnabledActionsExecuteCommand, false),
                Path = ReadString(xd, ConfigNames.ActionSettingsCommandPath),
                Arguments = ReadString(xd, ConfigNames.ActionSettingsCommandArguments),
            });
        }

        // Version 1.3.5 and earlier stored the email rate limit in seconds.
        // It's rounded up to whole minutes, with at least 1.
        private static int ReadLegacyRateLimitMinutes(XmlDocument xd)
        {
            int seconds = ReadInt(xd, ConfigNames.EmailOptionsRateLimitSeconds, NotificationEmail.DefaultRateLimitMinutes * 60);
            return Math.Max(1, (seconds + 59) / 60);
        }

        // tcpTrigger/enabledActions/emailNotification + tcpTrigger/email
        // Only added if the legacy <emailNotification> element exists.
        private static void ReadLegacyEmailAction(XmlDocument xd, ServiceConfig config)
        {
            if (ReadString(xd, ConfigNames.EnabledActionsEmailNotification) == null)
            {
                return;
            }

            config.Notifications.Add(new NotificationEmail
            {
                IsEnabled = ReadBool(xd, ConfigNames.EnabledActionsEmailNotification, false),
                SmtpServer = ReadString(xd, ConfigNames.EmailServer),
                Port = ReadString(xd, ConfigNames.EmailPort),
                Security = ReadBool(xd, ConfigNames.EmailIsTlsEnabled, false) ? EmailSecurity.StartTls : EmailSecurity.None,
                Username = ReadCredential(xd, ConfigNames.EmailUsername),
                Password = ReadCredential(xd, ConfigNames.EmailPassword),
                Recipients = ReadList(xd, ConfigNames.EmailRecipientListAddress),
                FromAddress = ReadString(xd, ConfigNames.EmailSenderAddress),
                FromDisplayName = ReadString(xd, ConfigNames.EmailSenderDisplayName),
                Subject = RenameLegacyVariables(ReadString(xd, ConfigNames.EmailMessageSubject)),
                Body = RenameLegacyVariables(ReadString(xd, ConfigNames.EmailMessageBody)),
                // A value of 0 or less is treated as 1.
                RateLimitMinutes = ReadLegacyRateLimitMinutes(xd),
                WaitSeconds = Math.Max(1, ReadInt(xd, ConfigNames.EmailOptionsBufferSeconds, NotificationEmail.DefaultWaitSeconds)),
            });
        }

        // Replaces variable names used by version 1.3.5 and earlier with their current names.
        private static string RenameLegacyVariables(string text)
        {
            return text?
                .Replace("{CONNECTION_LOG}", "{DETECTION_LOG}")
                .Replace("{INTERFACE_IP}", "{DESTINATION_IP}");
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

        // Returns the node at path as a Microsoft 365 sign-in method. A missing value is treated as a client secret.
        // Throws for an unknown value.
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
        // e.g. "/tcpTrigger/notifications/notification/enabled".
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
    }
}
