using System;

namespace tcpTrigger
{
    // Sends each detection to a syslog server.
    internal class NotificationSyslog : Notification
    {
        public const int DefaultPort = 514;

        public NotificationSyslog()
        {
            Name = "Send to syslog";
            Port = DefaultPort;
            Facility = SyslogFacility.Local0;
        }

        public string Server { get; set; }
        public int Port { get; set; }
        public SyslogProtocol Protocol { get; set; }
        public SyslogFacility Facility { get; set; }

        // After a failed send, detections aren't sent until this time, in UTC. MissedCount counts them.
        // Only used on the detection queue thread.
        public DateTime PausedUntil { get; set; }
        public int MissedCount { get; set; }

        // The open connection while detections are arriving, or null. Opened by the next detection, and closed once
        // none have been sent for 30 seconds, so it isn't held open between bursts.
        // Only used on the detection queue thread.
        public SyslogConnection Connection { get; set; }

        // When a detection was last sent over Connection, in UTC. Only used on the detection queue thread.
        public DateTime LastSendUtc { get; set; }
    }
}
