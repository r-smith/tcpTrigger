using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using tcpTrigger.GUI.Models;

namespace tcpTrigger.GUI.Configuration
{
    // Writes a ServiceConfig to tcpTrigger.xml, always in the current format.
    internal static class ConfigWriter
    {
        // Writes to a temporary file first, then swaps it in for the real file. If anything
        // fails partway through, the existing configuration file is left untouched.
        // Throws UnauthorizedAccessException or IOException if the file can't be written.
        public static void Save(ServiceConfig config, string path)
        {
            string tempPath = path + ".tmp";
            try
            {
                using (FileStream stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    Write(config, stream);

                    // Make sure the new file is fully written to disk before it replaces the old one.
                    stream.Flush(true);
                }

                if (File.Exists(path))
                {
                    // File.Replace keeps the existing file's attributes and permissions.
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch
            {
                DeleteIfPossible(tempPath);
                throw;
            }

            // Delete the version 1.3.5 config file. Any user can read it, and it can contain passwords and tokens.
            if (path == ConfigPaths.ProgramDataPath)
            {
                DeleteIfPossible(ConfigPaths.LegacyPath);
            }
        }

        // Returns the contents Save would write, as bytes. Used to send the configuration to the settings helper.
        public static byte[] ToBytes(ServiceConfig config)
        {
            using (MemoryStream stream = new MemoryStream())
            {
                Write(config, stream);
                return stream.ToArray();
            }
        }

        // Writes the configuration file's contents to the stream.
        private static void Write(ServiceConfig config, Stream stream)
        {
            using (XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true }))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement("tcpTrigger");

                WriteDetection(writer, config);
                WriteNotifications(writer, config);
                WriteIgnoreRules(writer, config);
                WriteExcludedInterfaces(writer, config);

                writer.WriteEndElement(); // End: tcpTrigger
                writer.WriteEndDocument();
            }
        }

        private static void WriteDetection(XmlWriter writer, ServiceConfig config)
        {
            writer.WriteStartElement("detection");

            writer.WriteStartElement("tcp");
            WriteText(writer, "enabled", XmlConvert.ToString(config.IsDetectTcpEnabled));
            writer.WriteEndElement(); // End: tcp

            writer.WriteStartElement("icmp");
            WriteText(writer, "enabled", XmlConvert.ToString(config.IsDetectIcmpEnabled));
            writer.WriteEndElement(); // End: icmp

            writer.WriteStartElement("udp");
            WriteText(writer, "enabled", XmlConvert.ToString(config.IsDetectUdpEnabled));
            writer.WriteEndElement(); // End: udp

            writer.WriteStartElement("ipv6");
            WriteText(writer, "enabled", XmlConvert.ToString(config.IsDetectIPv6Enabled));
            writer.WriteEndElement(); // End: ipv6

            writer.WriteStartElement("namePoison");
            WriteText(writer, "enabled", XmlConvert.ToString(config.IsDetectNamePoisonEnabled));
            WriteText(writer, "lookupName", config.NamePoisonLookupName);
            WriteText(writer, "minIntervalMinutes", XmlConvert.ToString(config.NamePoisonMinIntervalMinutes));
            WriteText(writer, "maxIntervalMinutes", XmlConvert.ToString(config.NamePoisonMaxIntervalMinutes));
            writer.WriteEndElement(); // End: namePoison

            writer.WriteEndElement(); // End: detection
        }

        private static void WriteNotifications(XmlWriter writer, ServiceConfig config)
        {
            writer.WriteStartElement("notifications");
            foreach (Notification notification in config.Notifications)
            {
                switch (notification)
                {
                    case NotificationLogFile log:
                        WriteLogFileNotification(writer, log);
                        break;
                    case NotificationCommand command:
                        WriteCommandNotification(writer, command);
                        break;
                    case NotificationEmail email:
                        WriteEmailNotification(writer, email);
                        break;
                    case NotificationWebhook webhook:
                        WriteWebhookNotification(writer, webhook);
                        break;
                    case NotificationSyslog syslog:
                        WriteSyslogNotification(writer, syslog);
                        break;
                    default:
                        break;
                }
            }
            writer.WriteEndElement(); // End: notifications
        }

        private static void WriteLogFileNotification(XmlWriter writer, NotificationLogFile log)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeLogFile);
            WriteText(writer, "enabled", XmlConvert.ToString(log.IsEnabled));
            WriteText(writer, "name", log.Name);
            WriteText(writer, "path", log.Path);
            WriteText(writer, "maxSizeMB", XmlConvert.ToString(log.MaxSizeMB));
            WriteText(writer, "rotations", XmlConvert.ToString(log.Rotations));
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteCommandNotification(XmlWriter writer, NotificationCommand app)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeCommand);
            WriteText(writer, "enabled", XmlConvert.ToString(app.IsEnabled));
            WriteText(writer, "name", app.Name);
            WriteText(writer, "path", app.Path);
            WriteText(writer, "arguments", app.Arguments);
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteEmailNotification(XmlWriter writer, NotificationEmail email)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeEmail);
            WriteText(writer, "enabled", XmlConvert.ToString(email.IsEnabled));
            WriteText(writer, "name", email.Name);

            // Only the chosen send method's settings are written, and for Microsoft 365, the chosen sign-in method's.
            if (email.SendMethod == EmailSendMethod.Microsoft365)
            {
                WriteText(writer, "sendMethod", ConfigNames.EmailSendMethodMicrosoft365);
                WriteText(writer, "tenantId", email.TenantId);
                WriteText(writer, "clientId", email.ClientId);
                if (email.AuthMethod == EmailAuthMethod.Certificate)
                {
                    WriteText(writer, "authMethod", ConfigNames.EmailAuthMethodCertificate);
                    WriteText(writer, "certificateThumbprint", email.CertificateThumbprint);
                }
                else
                {
                    WriteText(writer, "authMethod", ConfigNames.EmailAuthMethodClientSecret);
                    WriteSecret(writer, "clientSecret", email.ClientSecret);
                    if (email.ClientSecretExpires.HasValue)
                    {
                        WriteText(writer, "clientSecretExpires", XmlConvert.ToString(email.ClientSecretExpires.Value, ConfigNames.DateFormat));
                    }
                }
            }
            else
            {
                WriteText(writer, "sendMethod", ConfigNames.EmailSendMethodSmtp);
                WriteText(writer, "server", email.SmtpServer);
                WriteText(writer, "port", email.Port);
                WriteText(writer, "security", GetSecurityValue(email.Security));
                WriteSecret(writer, "username", email.Username);
                WriteSecret(writer, "password", email.Password);
            }

            writer.WriteStartElement("recipientList");
            foreach (string recipient in email.Recipients)
            {
                if (!string.IsNullOrWhiteSpace(recipient))
                {
                    WriteText(writer, "address", recipient.Trim());
                }
            }
            writer.WriteEndElement(); // End: recipientList

            WriteText(writer, "fromAddress", email.FromAddress);
            WriteText(writer, "fromDisplayName", email.FromDisplayName);
            WriteText(writer, "subject", email.Subject);
            WriteText(writer, "body", email.Body);
            writer.WriteStartElement("namePoison");
            WriteText(writer, "subject", email.NamePoisonSubject);
            WriteText(writer, "body", email.NamePoisonBody);
            writer.WriteEndElement(); // End: namePoison
            WriteText(writer, "rateLimitMinutes", XmlConvert.ToString(email.RateLimitMinutes));
            WriteText(writer, "waitSeconds", XmlConvert.ToString(email.WaitSeconds));
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteWebhookNotification(XmlWriter writer, NotificationWebhook webhook)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeWebhook);
            WriteText(writer, "enabled", XmlConvert.ToString(webhook.IsEnabled));
            WriteText(writer, "name", webhook.Name);
            WriteText(writer, "platform", GetPlatformValue(webhook.Platform));

            // A platform that can use a bot has a send method. A bot has a token and channel ID instead of a URL.
            bool canUseBot = NotificationWebhook.CanUseBot(webhook.Platform);
            if (canUseBot)
            {
                WriteText(writer, "sendMethod", webhook.SendMethod == WebhookSendMethod.Bot
                    ? ConfigNames.WebhookSendMethodBot
                    : ConfigNames.WebhookSendMethodWebhook);
            }
            if (canUseBot && webhook.SendMethod == WebhookSendMethod.Bot)
            {
                WriteSecret(writer, "token", webhook.Token);
                WriteText(writer, "channelId", webhook.ChannelId);
            }
            else
            {
                WriteSecret(writer, "url", webhook.Url);

                // ntfy can have an access token, for topics that need sign-in.
                if (webhook.Platform == WebhookPlatform.Ntfy && !string.IsNullOrWhiteSpace(webhook.Token))
                {
                    WriteSecret(writer, "token", webhook.Token);
                }
            }

            // Only the chosen platform's settings are written. Custom has a request body, the others a title and message.
            if (webhook.Platform == WebhookPlatform.Custom)
            {
                // Header values are encrypted, since they often hold API keys or tokens.
                writer.WriteStartElement("headers");
                foreach (KeyValuePair<string, string> header in webhook.Headers)
                {
                    writer.WriteStartElement("header");
                    writer.WriteAttributeString("name", RemoveInvalidXmlChars(header.Key));
                    writer.WriteAttributeString("encrypted", "true");
                    writer.WriteString(StringCipher.Encrypt(header.Value));
                    writer.WriteEndElement();
                }
                writer.WriteEndElement(); // End: headers

                WriteText(writer, "body", webhook.Body);
                writer.WriteStartElement("namePoison");
                WriteText(writer, "body", webhook.NamePoisonBody);
                writer.WriteEndElement(); // End: namePoison
            }
            else
            {
                WriteText(writer, "title", webhook.Title);
                WriteText(writer, "message", webhook.Message);
                writer.WriteStartElement("namePoison");
                WriteText(writer, "title", webhook.NamePoisonTitle);
                WriteText(writer, "message", webhook.NamePoisonMessage);
                writer.WriteEndElement(); // End: namePoison
            }

            WriteText(writer, "rateLimitMinutes", XmlConvert.ToString(webhook.RateLimitMinutes));
            WriteText(writer, "waitSeconds", XmlConvert.ToString(webhook.WaitSeconds));
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteSyslogNotification(XmlWriter writer, NotificationSyslog syslog)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeSyslog);
            WriteText(writer, "enabled", XmlConvert.ToString(syslog.IsEnabled));
            WriteText(writer, "name", syslog.Name);
            WriteText(writer, "server", syslog.Server);
            WriteText(writer, "port", syslog.Port);
            WriteText(writer, "protocol", GetSyslogProtocolValue(syslog.Protocol));
            WriteText(writer, "facility", syslog.Facility.ToString().ToLowerInvariant());
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteIgnoreRules(XmlWriter writer, ServiceConfig config)
        {
            writer.WriteStartElement("ignoreRules");
            foreach (IgnoreRule rule in config.IgnoreRules)
            {
                WriteIgnoreRule(writer, rule);
            }
            writer.WriteEndElement(); // End: ignoreRules
        }

        // Writes one <rule> element. Also used to export ignore rules.
        public static void WriteIgnoreRule(XmlWriter writer, IgnoreRule rule)
        {
            writer.WriteStartElement("rule");
            WriteText(writer, "enabled", XmlConvert.ToString(rule.IsEnabled));
            WriteText(writer, "name", rule.Name);
            WriteText(writer, "created", ToIso8601(rule.Created));
            WriteText(writer, "modified", ToIso8601(rule.Modified));
            if (rule.Expires.HasValue)
            {
                WriteText(writer, "expires", ToIso8601(rule.Expires.Value));
            }
            if (rule.ScheduleDays != null || rule.ScheduleHours != null)
            {
                writer.WriteStartElement("schedule");
                WriteText(writer, "days", rule.ScheduleDays ?? "");
                WriteText(writer, "hours", rule.ScheduleHours ?? "");
                writer.WriteEndElement(); // End: schedule
            }
            if (!string.IsNullOrEmpty(rule.Notes))
            {
                WriteText(writer, "notes", rule.Notes);
            }

            writer.WriteStartElement("sourceList");
            foreach (string source in rule.Sources)
            {
                WriteText(writer, "source", source);
            }
            writer.WriteEndElement(); // End: sourceList

            writer.WriteStartElement("destinationList");
            foreach (string destination in rule.Destinations)
            {
                WriteText(writer, "destination", destination);
            }
            writer.WriteEndElement(); // End: destinationList

            writer.WriteStartElement("serviceList");
            foreach (string service in rule.Services)
            {
                WriteText(writer, "service", service);
            }
            writer.WriteEndElement(); // End: serviceList

            writer.WriteEndElement(); // End: rule
        }

        private static void WriteExcludedInterfaces(XmlWriter writer, ServiceConfig config)
        {
            writer.WriteStartElement("networkInterfaceExcludeList");
            foreach (string deviceGuid in config.ExcludedNetworkInterfaces)
            {
                WriteText(writer, "deviceGuid", deviceGuid);
            }
            writer.WriteEndElement(); // End: networkInterfaceExcludeList
        }

        // Writes a value encrypted, or an empty element if there is no value.
        private static void WriteSecret(XmlWriter writer, string elementName, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                WriteText(writer, elementName, null);
                return;
            }

            writer.WriteStartElement(elementName);
            writer.WriteAttributeString("encrypted", "true");
            writer.WriteString(StringCipher.Encrypt(value));
            writer.WriteEndElement();
        }

        // Cleanup after a failed save. A leftover temp file is harmless, so errors are ignored.
        private static void DeleteIfPossible(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
                // Ignore.
            }
        }

        // Unset timestamps (DateTime.MinValue) are written as an empty string.
        private static string ToIso8601(DateTime dateTime)
        {
            return dateTime == DateTime.MinValue
                ? string.Empty
                : dateTime.ToUniversalTime().ToString("u").Replace(" ", "T");
        }

        // Returns the config value for an email security setting.
        private static string GetSecurityValue(EmailSecurity security)
        {
            switch (security)
            {
                case EmailSecurity.StartTls:
                    return ConfigNames.EmailSecurityStartTls;
                case EmailSecurity.Tls:
                    return ConfigNames.EmailSecurityTls;
                default:
                    return ConfigNames.EmailSecurityNone;
            }
        }

        private static string GetSyslogProtocolValue(SyslogProtocol protocol)
        {
            switch (protocol)
            {
                case SyslogProtocol.Tcp:
                    return ConfigNames.SyslogProtocolTcp;
                case SyslogProtocol.Tls:
                    return ConfigNames.SyslogProtocolTls;
                default:
                    return ConfigNames.SyslogProtocolUdp;
            }
        }

        private static string GetPlatformValue(WebhookPlatform platform)
        {
            switch (platform)
            {
                case WebhookPlatform.MicrosoftTeams:
                    return ConfigNames.WebhookPlatformMicrosoftTeams;
                case WebhookPlatform.Slack:
                    return ConfigNames.WebhookPlatformSlack;
                case WebhookPlatform.Discord:
                    return ConfigNames.WebhookPlatformDiscord;
                case WebhookPlatform.GoogleChat:
                    return ConfigNames.WebhookPlatformGoogleChat;
                case WebhookPlatform.Ntfy:
                    return ConfigNames.WebhookPlatformNtfy;
                case WebhookPlatform.Webex:
                    return ConfigNames.WebhookPlatformWebex;
                default:
                    return ConfigNames.WebhookPlatformCustom;
            }
        }

        // Writes an element with text, leaving out characters XML can't store, such as control characters pasted from
        // another program. XmlWriter would otherwise throw, and the file wouldn't be written.
        internal static void WriteText(XmlWriter writer, string name, string value)
        {
            writer.WriteElementString(name, RemoveInvalidXmlChars(value));
        }

        private static string RemoveInvalidXmlChars(string text)
        {
            if (text == null)
            {
                return null;
            }

            StringBuilder cleaned = new StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    // A character outside the Basic Multilingual Plane, such as some symbols, takes two chars.
                    cleaned.Append(c).Append(text[i + 1]);
                    i++;
                }
                else if (XmlConvert.IsXmlChar(c))
                {
                    cleaned.Append(c);
                }
            }
            return cleaned.ToString();
        }
    }
}
