using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing;

namespace tcpTrigger
{
    // Writes to the tcpTrigger event log: status events to tcpTrigger/Operational, and detections to
    // tcpTrigger/Detections. Both are defined in EventLog\tcpTrigger.man.
    internal static class Logger
    {
        // Event IDs used in the tcpTrigger event log. The first digit gives the severity: 1 is information, 2 is a
        // detection, 3 is a warning, and 4 is an error. Detections are 200 to 203, and ignored detections 210 to 213.
        // Other IDs have four digits: the middle two give the topic, and the last numbers the event within it. A topic
        // uses the same middle digits at every severity, so webhook events are 1050, 3050, and 4050.
        // Topics: 00 service, 01 settings, 02 network, 03 log file, 04 email, 05 webhook, 06 syslog, 07 command,
        // 08 name poisoning, and 09 any notification.
        // Each must match an event in EventLog\tcpTrigger.man.
        public enum EventCode
        {
            ServiceStarting = 1000,
            ServiceStopped = 1001,
            ConfigurationApplied = 1010,
            ConfigurationReloading = 1011,
            IgnoreRuleExpired = 1012,
            NetworkChangeDetected = 1020,
            NetworkInterfaces = 1021,
            LogRotated = 1030,
            EmailSent = 1040,
            TestEmailSent = 1041,
            WebhookSent = 1050,

            DetectedIcmp = 200,
            DetectedTcp = 201,
            DetectedUdp = 202,
            DetectedNamePoisoning = 203,

            IgnoredIcmp = 210,
            IgnoredTcp = 211,
            IgnoredUdp = 212,
            IgnoredNamePoisoning = 213,

            IgnoreRuleInvalid = 3010,
            LogPathInaccessible = 3030,
            LogPathDuplicate = 3031,
            LogFileNotWritable = 3032,
            EmailSettingsIncomplete = 3040,
            EmailRecipientsRejected = 3041,
            ClientSecretExpiring = 3042,
            CertificateExpiring = 3043,
            EmailCertificateUnusable = 3044,
            WebhookSettingsIncomplete = 3050,
            SyslogSettingsIncomplete = 3060,
            SyslogDetectionsMissed = 3061,
            CommandPathMissing = 3070,
            NotificationSourcesSkipped = 3090,

            StartFailed = 4000,
            ServiceStoppedOnError = 4001,
            QueuedDetectionsDropped = 4002,
            DetectionQueueFull = 4003,
            ReloadFailed = 4010,
            InterfaceBindFailed = 4020,
            InterfaceMonitoringStopped = 4021,
            NoInterfacesMonitored = 4022,
            NetworkCheckFailed = 4023,
            PacketProcessingFailed = 4024,
            LogWriteFailed = 4030,
            LogRotationFailed = 4031,
            EmailSendFailed = 4040,
            CredentialCheckFailed = 4041,
            TestEmailFailed = 4042,
            WebhookSendFailed = 4050,
            SyslogSendFailed = 4060,
            CommandFailed = 4070,
            NamePoisoningLookupFailed = 4080,
            NotificationFailed = 4090,
        }

        // An event can't be larger than 64 KB. At 2 bytes per character, this leaves room for the rest of the event.
        private const int MaxMessageLength = 31000;

        // The provider's ID, from EventLog\tcpTrigger.man. Must match it exactly, and never change.
        private static readonly Guid s_providerId = new Guid("D5775937-ABBA-4D71-ACD1-8C68F7AE8881");

        // Which channel an event goes to. Channels are numbered from 16 in the order tcpTrigger.man declares them, and
        // each gets a keyword bit counting down from the top bit.
        private const byte OperationalChannel = 0x10;
        private const byte DetectionsChannel = 0x11;
        private const byte IgnoredChannel = 0x12;
        private const long OperationalKeyword = unchecked((long)0x8000000000000000);
        private const long DetectionsKeyword = 0x4000000000000000;
        private const long IgnoredKeyword = 0x2000000000000000;

        private const byte LevelError = 2;
        private const byte LevelWarning = 3;
        private const byte LevelInformational = 4;

        // Tasks, shown in Event Viewer's Task Category column. A status event's task is StatusTaskBase plus the event
        // ID's topic, so 4050 is 105, Webhook. A detection's or ignored detection's task is DetectionTaskBase plus the
        // event ID's last digit, so 211 is 201, TCP connection. tcpTrigger.man gives each event the same task.
        private const int StatusTaskBase = 100;
        private const int DetectionTaskBase = 200;

        // An ignored detection's event ID is its detection's ID plus this.
        private const int IgnoredIdOffset = 10;

        // Registered on the first write. Null until then, and while registering fails, so the next write tries again.
        private static volatile EventProvider s_provider;
        private static readonly object s_providerLock = new object();

        // Errors that can repeat for every detection. Each is written at most once every 5 minutes.
        private static readonly HashSet<EventCode> s_repeatingErrors = new HashSet<EventCode>
        {
            EventCode.LogWriteFailed,
            EventCode.EmailSendFailed,
            EventCode.WebhookSendFailed,
            EventCode.SyslogSendFailed,
            EventCode.CommandFailed,
            EventCode.PacketProcessingFailed,
            EventCode.NotificationFailed,
        };

        private static readonly TimeSpan s_repeatWindow = TimeSpan.FromMinutes(5);

        // When each repeating error was last written.
        private static readonly Dictionary<EventCode, DateTime> s_lastWritten = new Dictionary<EventCode, DateTime>();
        private static readonly object s_lastWrittenLock = new object();

        public static void Write(string message, EventCode eventCode)
        {
            WriteStatus(message, LevelInformational, eventCode);
        }

        public static void WriteWarning(string message, EventCode eventCode)
        {
            WriteStatus(message, LevelWarning, eventCode);
        }

        public static void WriteError(string message, EventCode eventCode)
        {
            if (s_repeatingErrors.Contains(eventCode))
            {
                lock (s_lastWrittenLock)
                {
                    if (s_lastWritten.TryGetValue(eventCode, out DateTime last)
                        && DateTime.UtcNow - last < s_repeatWindow)
                    {
                        return;
                    }
                    s_lastWritten[eventCode] = DateTime.UtcNow;
                }
                message += $"{Environment.NewLine}{Environment.NewLine}If this error repeats, it won't be logged again for 5 minutes.";
            }

            WriteStatus(message, LevelError, eventCode);
        }

        // True if tcpTrigger/Ignored is enabled. Checked before building an ignored detection's fields, so ignored
        // detections cost almost nothing if an admin turns the channel off.
        public static bool IsIgnoredLogEnabled
        {
            get
            {
                EventProvider provider = GetProvider();
                return provider != null && provider.IsEnabled(LevelInformational, IgnoredKeyword);
            }
        }

        // Each detection method writes to tcpTrigger/Detections. With `ignoreRule`, it writes the ignored detection to
        // tcpTrigger/Ignored instead, with the rule's name as the last field.

        public static void WriteIcmpDetection(
            string sourceIp, string destinationIp, string ttl, string icmpType, string ignoreRule = null)
        {
            WriteDetection(EventCode.DetectedIcmp, ignoreRule, sourceIp, destinationIp, ttl, icmpType);
        }

        public static void WriteTcpDetection(
            string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, string ttl, string tcpFlags,
            string ignoreRule = null)
        {
            WriteDetection(
                EventCode.DetectedTcp, ignoreRule, sourceIp, sourcePort, destinationIp, destinationPort, ttl, tcpFlags);
        }

        public static void WriteUdpDetection(
            string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, string ttl,
            string ignoreRule = null)
        {
            WriteDetection(
                EventCode.DetectedUdp, ignoreRule, sourceIp, sourcePort, destinationIp, destinationPort, ttl);
        }

        public static void WriteNamePoisoningDetection(
            string protocol, string sourceIp, string destinationIp, string lookupName, string answeredWith,
            string allSourceIps, string ttl, string ignoreRule = null)
        {
            WriteDetection(
                EventCode.DetectedNamePoisoning, ignoreRule, protocol, sourceIp, destinationIp, lookupName, answeredWith,
                allSourceIps, ttl);
        }

        // Writes a status event to tcpTrigger/Operational, with the message as its one field.
        private static void WriteStatus(string message, byte level, EventCode eventCode)
        {
            if (message.Length > MaxMessageLength)
            {
                message = message.Substring(0, MaxMessageLength) + $"{Environment.NewLine}{Environment.NewLine}(Message truncated.)";
            }

            int task = StatusTaskBase + (int)eventCode / 10 % 100;
            EventDescriptor descriptor = new EventDescriptor(
                (int)eventCode, 0, OperationalChannel, level, 0, task, OperationalKeyword);
            try
            {
                GetProvider()?.WriteEvent(ref descriptor, message);
            }
            catch
            {
                // The event log couldn't be written.
            }
        }

        // Writes a detection to tcpTrigger/Detections, or with `ignoreRule`, to tcpTrigger/Ignored. The fields must be
        // in the order, and have the types, that the event's template in tcpTrigger.man declares.
        private static void WriteDetection(EventCode eventCode, string ignoreRule, params object[] fields)
        {
            int eventId = (int)eventCode;
            byte channel = DetectionsChannel;
            long keyword = DetectionsKeyword;
            if (ignoreRule != null)
            {
                eventId += IgnoredIdOffset;
                channel = IgnoredChannel;
                keyword = IgnoredKeyword;
                Array.Resize(ref fields, fields.Length + 1);
                fields[fields.Length - 1] = ignoreRule;
            }

            int task = DetectionTaskBase + eventId % 10;
            EventDescriptor descriptor = new EventDescriptor(eventId, 0, channel, LevelInformational, 0, task, keyword);
            try
            {
                GetProvider()?.WriteEvent(ref descriptor, fields);
            }
            catch
            {
                // The event log couldn't be written.
            }
        }

        // Returns the provider, registering it on the first call. Returns null if registering fails.
        private static EventProvider GetProvider()
        {
            // Once registered, skip the lock. Ignored packets check IsIgnoredLogEnabled, so this runs on the packet
            // threads.
            EventProvider provider = s_provider;
            if (provider != null)
            {
                return provider;
            }

            lock (s_providerLock)
            {
                if (s_provider == null)
                {
                    try
                    {
                        s_provider = new EventProvider(s_providerId);
                    }
                    catch
                    {
                        // Try again on the next write.
                    }
                }
                return s_provider;
            }
        }
    }
}
