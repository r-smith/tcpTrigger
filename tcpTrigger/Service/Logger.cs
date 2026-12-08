using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace tcpTrigger
{
    // Writes to the tcpTrigger log in the Windows event log.
    internal static class Logger
    {
        // Event IDs used in the tcpTrigger event log. The first digit gives the severity: 1 is information, 2 is a
        // detection, 3 is a warning, and 4 is an error. Detections are 200 to 203. Other IDs have four digits: the
        // middle two give the topic, and the last numbers the event within it. A topic uses the same middle digits at
        // every severity, so webhook events are 1050, 3050, and 4050.
        // Topics: 00 service, 01 settings, 02 network, 03 log file, 04 email, 05 webhook, 06 syslog, 07 command,
        // 08 name poison, and 09 any notification.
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

        // The event log rejects messages longer than 31,839 bytes. Leave room for the message.
        private const int MaxMessageLength = 31000;

        private const string EventSource = "tcpTrigger";

        // Reused for every write. Creating one per write is slow, since each one looks up the event source and opens a
        // new handle. Null until the first write, and after a failed write.
        private static EventLog s_eventLog;
        private static readonly object s_eventLogLock = new object();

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
            WriteEventLog(message, EventLogEntryType.Information, eventCode);
        }

        public static void WriteWarning(string message, EventCode eventCode)
        {
            WriteEventLog(message, EventLogEntryType.Warning, eventCode);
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

            WriteEventLog(message, EventLogEntryType.Error, eventCode);
        }

        private static void WriteEventLog(string message, EventLogEntryType type, EventCode eventCode)
        {
            if (message.Length > MaxMessageLength)
            {
                message = message.Substring(0, MaxMessageLength) + $"{Environment.NewLine}{Environment.NewLine}(Message truncated.)";
            }

            lock (s_eventLogLock)
            {
                // A failed write can mean the handle stopped working, such as after the Windows Event Log service
                // restarted. Try once more with a new one.
                if (!TryWriteEntry(message, type, eventCode))
                {
                    TryWriteEntry(message, type, eventCode);
                }
            }
        }

        // Returns false if the write failed. The EventLog is then discarded, so the next write opens a new one.
        private static bool TryWriteEntry(string message, EventLogEntryType type, EventCode eventCode)
        {
            try
            {
                if (s_eventLog == null)
                {
                    s_eventLog = new EventLog { Source = EventSource };
                }
                s_eventLog.WriteEntry(message, type, (int)eventCode);
                return true;
            }
            catch
            {
                s_eventLog?.Dispose();
                s_eventLog = null;
                return false;
            }
        }
    }
}
