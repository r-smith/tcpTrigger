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
        // detection, 3 is a warning, and 4 is an error. Detections are 200 to 203. Other IDs have four digits: the
        // middle two give the topic, and the last numbers the event within it. A topic uses the same middle digits at
        // every severity, so webhook events are 1050, 3050, and 4050.
        // Topics: 00 service, 01 settings, 02 network, 03 log file, 04 email, 05 webhook, 06 syslog, 07 command,
        // 08 name poison, and 09 any notification.
        // Each must match an event in EventLog\tcpTrigger.man.
        public enum EventCode
        {
            ServiceStarting = 1000,
            ServiceStopped = 1001,
            ConfigurationApplied = 1010,
            ConfigurationReloading = 1011,
            NetworkChangeDetected = 1020,
            NetworkInterfaces = 1021,
            LogRotated = 1030,
            EmailSent = 1040,
            WebhookSent = 1050,

            DetectedIcmp = 200,
            DetectedTcp = 201,
            DetectedUdp = 202,
            DetectedNamePoison = 203,

            IgnoreRuleInvalid = 3010,
            LogPathInaccessible = 3030,
            EmailSettingsIncomplete = 3040,
            EmailRecipientsRejected = 3041,
            ClientSecretExpiring = 3042,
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
            ClientSecretCheckFailed = 4041,
            WebhookSendFailed = 4050,
            SyslogSendFailed = 4060,
            CommandFailed = 4070,
            NamePoisonLookupFailed = 4080,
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
        private const long OperationalKeyword = unchecked((long)0x8000000000000000);
        private const long DetectionsKeyword = 0x4000000000000000;

        private const byte LevelError = 2;
        private const byte LevelWarning = 3;
        private const byte LevelInformational = 4;

        // Status events' tasks, shown in Event Viewer's Task Category column, are this plus the event ID's topic, so
        // 4050 is 105, Webhook. Detections' tasks are their event IDs. tcpTrigger.man gives each event the same task.
        private const int StatusTaskBase = 100;

        // Registered on the first write. Null until then, and while registering fails, so the next write tries again.
        private static EventProvider s_provider;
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

        public static void WriteIcmpDetection(string sourceIp, string destinationIp, string ttl, string icmpType)
        {
            WriteDetection(EventCode.DetectedIcmp, sourceIp, destinationIp, ttl, icmpType);
        }

        public static void WriteTcpDetection(
            string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, string ttl, string tcpFlags)
        {
            WriteDetection(EventCode.DetectedTcp, sourceIp, sourcePort, destinationIp, destinationPort, ttl, tcpFlags);
        }

        public static void WriteUdpDetection(
            string sourceIp, ushort sourcePort, string destinationIp, ushort destinationPort, string ttl)
        {
            WriteDetection(EventCode.DetectedUdp, sourceIp, sourcePort, destinationIp, destinationPort, ttl);
        }

        public static void WriteNamePoisonDetection(
            string protocol, string sourceIp, string destinationIp, string lookupName, string answeredWith,
            string allSourceIps, string ttl)
        {
            WriteDetection(
                EventCode.DetectedNamePoison, protocol, sourceIp, destinationIp, lookupName, answeredWith, allSourceIps, ttl);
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

        // Writes a detection to tcpTrigger/Detections. The fields must be in the order, and have the types, that the
        // event's template in tcpTrigger.man declares.
        private static void WriteDetection(EventCode eventCode, params object[] fields)
        {
            EventDescriptor descriptor = new EventDescriptor(
                (int)eventCode, 0, DetectionsChannel, LevelInformational, 0, (int)eventCode, DetectionsKeyword);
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
