namespace tcpTrigger.GUI.Models
{
    public class NotificationCommand : Notification
    {
        public const int DefaultRateLimitMinutes = 5;
        public const int DefaultWaitSeconds = 30;

        public NotificationCommand()
        {
            Type = NotificationType.Command;
            Name = "Run command";
            RateLimitMinutes = DefaultRateLimitMinutes;
            WaitSeconds = DefaultWaitSeconds;
        }

        public string Path { get; set; }
        public string Arguments { get; set; }
        public CommandFrequency Frequency { get; set; }

        // Only used when the command is grouped by source IP.
        public int RateLimitMinutes { get; set; }
        public int WaitSeconds { get; set; }
    }
}
