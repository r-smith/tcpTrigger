using System;
using System.IO;

namespace tcpTrigger
{
    // Writes each detection to a log file.
    internal class NotificationLogFile : Notification
    {
        // Used when the config doesn't set them. Values outside 1 to the limit are clamped to it.
        public const int DefaultMaxSizeMB = 25;
        public const int MaxSizeMBLimit = 1024;
        public const int DefaultRotations = 1;
        public const int RotationsLimit = 50;

        public NotificationLogFile()
        {
            Name = "Write to log file";
            MaxSizeMB = DefaultMaxSizeMB;
            Rotations = DefaultRotations;
        }

        public string Path { get; set; }

        // The log file is rotated once it reaches this size.
        public int MaxSizeMB { get; set; }

        // How many rotated copies to keep: .1 is the newest, and the oldest is replaced.
        public int Rotations { get; set; }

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
