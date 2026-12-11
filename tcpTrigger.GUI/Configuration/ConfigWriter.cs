using System;
using System.Collections.Generic;
using System.IO;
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
            writer.WriteElementString("enabled", XmlConvert.ToString(config.IsDetectTcpEnabled));
            writer.WriteEndElement(); // End: tcp

            writer.WriteStartElement("icmp");
            writer.WriteElementString("enabled", XmlConvert.ToString(config.IsDetectIcmpEnabled));
            writer.WriteEndElement(); // End: icmp

            writer.WriteStartElement("udp");
            writer.WriteElementString("enabled", XmlConvert.ToString(config.IsDetectUdpEnabled));
            writer.WriteEndElement(); // End: udp

            writer.WriteStartElement("ipv6");
            writer.WriteElementString("enabled", XmlConvert.ToString(config.IsDetectIPv6Enabled));
            writer.WriteEndElement(); // End: ipv6

            writer.WriteStartElement("namePoison");
            writer.WriteElementString("enabled", XmlConvert.ToString(config.IsDetectNamePoisonEnabled));
            writer.WriteElementString("lookupName", config.NamePoisonLookupName);
            writer.WriteElementString("minIntervalMinutes", XmlConvert.ToString(config.NamePoisonMinIntervalMinutes));
            writer.WriteElementString("maxIntervalMinutes", XmlConvert.ToString(config.NamePoisonMaxIntervalMinutes));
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
            writer.WriteElementString("enabled", XmlConvert.ToString(log.IsEnabled));
            writer.WriteElementString("name", log.Name);
            writer.WriteElementString("path", log.Path);
            writer.WriteElementString("maxSizeMB", XmlConvert.ToString(log.MaxSizeMB));
            writer.WriteElementString("rotations", XmlConvert.ToString(log.Rotations));
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteCommandNotification(XmlWriter writer, NotificationCommand app)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeCommand);
            writer.WriteElementString("enabled", XmlConvert.ToString(app.IsEnabled));
            writer.WriteElementString("name", app.Name);
            writer.WriteElementString("path", app.Path);
            writer.WriteElementString("arguments", app.Arguments);
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteEmailNotification(XmlWriter writer, NotificationEmail email)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeEmail);
            writer.WriteElementString("enabled", XmlConvert.ToString(email.IsEnabled));
            writer.WriteElementString("name", email.Name);

            // Only the chosen send method's settings are written, and for Microsoft 365, the chosen sign-in method's.
            if (email.SendMethod == EmailSendMethod.Microsoft365)
            {
                writer.WriteElementString("sendMethod", ConfigNames.EmailSendMethodMicrosoft365);
                writer.WriteElementString("tenantId", email.TenantId);
                writer.WriteElementString("clientId", email.ClientId);
                if (email.AuthMethod == EmailAuthMethod.Certificate)
                {
                    writer.WriteElementString("authMethod", ConfigNames.EmailAuthMethodCertificate);
                    writer.WriteElementString("certificateThumbprint", email.CertificateThumbprint);
                }
                else
                {
                    writer.WriteElementString("authMethod", ConfigNames.EmailAuthMethodClientSecret);
                    WriteSecret(writer, "clientSecret", email.ClientSecret);
                    if (email.ClientSecretExpires.HasValue)
                    {
                        writer.WriteElementString("clientSecretExpires", XmlConvert.ToString(email.ClientSecretExpires.Value, ConfigNames.DateFormat));
                    }
                }
            }
            else
            {
                writer.WriteElementString("sendMethod", ConfigNames.EmailSendMethodSmtp);
                writer.WriteElementString("server", email.SmtpServer);
                writer.WriteElementString("port", email.Port);
                writer.WriteElementString("security", GetSecurityValue(email.Security));
                WriteSecret(writer, "username", email.Username);
                WriteSecret(writer, "password", email.Password);
            }

            writer.WriteStartElement("recipientList");
            foreach (string recipient in email.Recipients)
            {
                if (!string.IsNullOrWhiteSpace(recipient))
                {
                    writer.WriteElementString("address", recipient.Trim());
                }
            }
            writer.WriteEndElement(); // End: recipientList

            writer.WriteElementString("fromAddress", email.FromAddress);
            writer.WriteElementString("fromDisplayName", email.FromDisplayName);
            writer.WriteElementString("subject", email.Subject);
            writer.WriteElementString("body", email.Body);
            writer.WriteStartElement("namePoison");
            writer.WriteElementString("subject", email.NamePoisonSubject);
            writer.WriteElementString("body", email.NamePoisonBody);
            writer.WriteEndElement(); // End: namePoison
            writer.WriteElementString("rateLimitMinutes", XmlConvert.ToString(email.RateLimitMinutes));
            writer.WriteElementString("waitSeconds", XmlConvert.ToString(email.WaitSeconds));
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteWebhookNotification(XmlWriter writer, NotificationWebhook webhook)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeWebhook);
            writer.WriteElementString("enabled", XmlConvert.ToString(webhook.IsEnabled));
            writer.WriteElementString("name", webhook.Name);
            writer.WriteElementString("platform", GetPlatformValue(webhook.Platform));

            // A platform that can use a bot has a send method. A bot has a token and channel ID instead of a URL.
            bool canUseBot = NotificationWebhook.CanUseBot(webhook.Platform);
            if (canUseBot)
            {
                writer.WriteElementString("sendMethod", webhook.SendMethod == WebhookSendMethod.Bot
                    ? ConfigNames.WebhookSendMethodBot
                    : ConfigNames.WebhookSendMethodWebhook);
            }
            if (canUseBot && webhook.SendMethod == WebhookSendMethod.Bot)
            {
                WriteSecret(writer, "token", webhook.Token);
                writer.WriteElementString("channelId", webhook.ChannelId);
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
                    writer.WriteAttributeString("name", header.Key);
                    writer.WriteAttributeString("encrypted", "true");
                    writer.WriteString(StringCipher.Encrypt(header.Value));
                    writer.WriteEndElement();
                }
                writer.WriteEndElement(); // End: headers

                writer.WriteElementString("body", webhook.Body);
                writer.WriteStartElement("namePoison");
                writer.WriteElementString("body", webhook.NamePoisonBody);
                writer.WriteEndElement(); // End: namePoison
            }
            else
            {
                writer.WriteElementString("title", webhook.Title);
                writer.WriteElementString("message", webhook.Message);
                writer.WriteStartElement("namePoison");
                writer.WriteElementString("title", webhook.NamePoisonTitle);
                writer.WriteElementString("message", webhook.NamePoisonMessage);
                writer.WriteEndElement(); // End: namePoison
            }

            writer.WriteElementString("rateLimitMinutes", XmlConvert.ToString(webhook.RateLimitMinutes));
            writer.WriteElementString("waitSeconds", XmlConvert.ToString(webhook.WaitSeconds));
            writer.WriteEndElement(); // End: notification
        }

        private static void WriteSyslogNotification(XmlWriter writer, NotificationSyslog syslog)
        {
            writer.WriteStartElement("notification");
            writer.WriteAttributeString("type", ConfigNames.NotificationTypeSyslog);
            writer.WriteElementString("enabled", XmlConvert.ToString(syslog.IsEnabled));
            writer.WriteElementString("name", syslog.Name);
            writer.WriteElementString("server", syslog.Server);
            writer.WriteElementString("port", syslog.Port);
            writer.WriteElementString("protocol", GetSyslogProtocolValue(syslog.Protocol));
            writer.WriteElementString("facility", syslog.Facility.ToString().ToLowerInvariant());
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
            writer.WriteElementString("enabled", XmlConvert.ToString(rule.IsEnabled));
            writer.WriteElementString("name", rule.Name);
            writer.WriteElementString("created", ToIso8601(rule.Created));
            writer.WriteElementString("modified", ToIso8601(rule.Modified));
            if (!string.IsNullOrEmpty(rule.Notes))
            {
                writer.WriteElementString("notes", rule.Notes);
            }

            writer.WriteStartElement("sourceList");
            foreach (string source in rule.Sources)
            {
                writer.WriteElementString("source", source);
            }
            writer.WriteEndElement(); // End: sourceList

            writer.WriteStartElement("destinationList");
            foreach (string destination in rule.Destinations)
            {
                writer.WriteElementString("destination", destination);
            }
            writer.WriteEndElement(); // End: destinationList

            writer.WriteStartElement("serviceList");
            foreach (string service in rule.Services)
            {
                writer.WriteElementString("service", service);
            }
            writer.WriteEndElement(); // End: serviceList

            writer.WriteEndElement(); // End: rule
        }

        private static void WriteExcludedInterfaces(XmlWriter writer, ServiceConfig config)
        {
            writer.WriteStartElement("networkInterfaceExcludeList");
            foreach (string deviceGuid in config.ExcludedNetworkInterfaces)
            {
                writer.WriteElementString("deviceGuid", deviceGuid);
            }
            writer.WriteEndElement(); // End: networkInterfaceExcludeList
        }

        // Writes a value encrypted, or an empty element if there is no value.
        private static void WriteSecret(XmlWriter writer, string elementName, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                writer.WriteElementString(elementName, null);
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
    }
}
