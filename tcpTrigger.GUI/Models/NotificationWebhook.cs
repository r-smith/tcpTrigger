namespace tcpTrigger.GUI.Models
{
    public class NotificationWebhook : Notification
    {
        public const int DefaultRateLimitSeconds = 300;
        public const int DefaultWaitSeconds = 30;
        public const string DefaultTitle = "Suspicious network activity from {SOURCE_IP}";
        public const string DefaultMessage =
            "tcpTrigger on {SENSOR_NAME} detected activity from {SOURCE_IP}.\r\n"
            + "Hostname: {SOURCE_HOSTNAME}\r\n"
            + "Likely OS: {SOURCE_OS_GUESS}\r\n"
            + "Probed services: {DESTINATION_SERVICES}";
        public const string DefaultBody =
            "{\r\n"
            + "  \"sensor\": \"{SENSOR_NAME}\",\r\n"
            + "  \"source\": \"{SOURCE_IP}\",\r\n"
            + "  \"hostname\": \"{SOURCE_HOSTNAME}\",\r\n"
            + "  \"services\": \"{DESTINATION_SERVICES}\",\r\n"
            + "  \"count\": {DETECTION_COUNT},\r\n"
            + "  \"log\": \"{DETECTION_LOG}\"\r\n"
            + "}";

        public NotificationWebhook()
        {
            Type = NotificationType.Webhook;
            Name = "Send webhook";
            RateLimitSeconds = DefaultRateLimitSeconds;
            WaitSeconds = DefaultWaitSeconds;
        }

        public WebhookPlatform Platform { get; set; }
        public string Url { get; set; }

        // Used by every platform except Custom. The title is optional.
        public string Title { get; set; }
        public string Message { get; set; }

        // Used by the Custom platform: the JSON request body.
        public string Body { get; set; }

        public int RateLimitSeconds { get; set; }
        public int WaitSeconds { get; set; }
    }
}
