namespace tcpTrigger.GUI.Models
{
    public class NotificationLogFile : Notification
    {
        public const int DefaultMaxSizeMB = 25;
        public const int DefaultRotations = 1;

        public NotificationLogFile()
        {
            Type = NotificationType.LogFile;
            Name = "Write to log file";
            MaxSizeMB = DefaultMaxSizeMB;
            Rotations = DefaultRotations;
        }

        public string Path { get; set; }
        public int MaxSizeMB { get; set; }
        public int Rotations { get; set; }
    }
}
