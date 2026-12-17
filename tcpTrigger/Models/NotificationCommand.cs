namespace tcpTrigger
{
    // Runs a command (program or script) for each detection, or once per source IP.
    internal class NotificationCommand : BatchedNotification
    {
        public const int DefaultRateLimitMinutes = 5;
        public const int DefaultWaitSeconds = 30;

        public NotificationCommand()
        {
            Name = "Run command";
            RateLimitMinutes = DefaultRateLimitMinutes;
            WaitSeconds = DefaultWaitSeconds;
        }

        public string Path { get; set; }

        // Variables in the arguments are replaced with the detection details.
        public string Arguments { get; set; }

        // Once per source IP batches the detections like an email, using the wait time and rate limit.
        public CommandFrequency Frequency { get; set; }
    }
}
