using System;
using System.IO;

namespace tcpTrigger
{
    // Writes each detection to a log file.
    internal class NotificationLogFile : Notification
    {
        public NotificationLogFile()
        {
            Name = "Write to log file";
        }

        public string Path { get; set; }

        // Set when the log file can't be rotated. No more detections are written to it.
        public bool HasFailed { get; set; }

        // The open log file while detections are arriving, or null. Opened by the next detection, and closed once
        // none have been written for a few seconds, so the file isn't held open between bursts.
        // Only used on the detection queue thread.
        public StreamWriter Writer { get; set; }

        // When a detection was last written to Writer, in UTC. Only used on the detection queue thread.
        public DateTime LastWriteUtc { get; set; }
    }
}
