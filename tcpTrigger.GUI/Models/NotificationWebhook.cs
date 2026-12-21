using System.Collections.Generic;

namespace tcpTrigger.GUI.Models
{
    public class NotificationWebhook : Notification
    {
        public const int DefaultRateLimitMinutes = 5;
        public const int DefaultWaitSeconds = 30;
        public const string DefaultTitle = "Alert: Suspicious network activity from {SOURCE_IP}";
        public const string DefaultMessage =
            "tcpTrigger caught {SOURCE_IP} probing {SENSOR_NAME}.\r\n"
            + "Hostname: {SOURCE_HOSTNAME|Unknown}\r\n"
            + "OS guess: {SOURCE_OS_GUESS}\r\n"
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

        // The name poisoning title, message and body, filled in for each new webhook notification.
        public const string DefaultNamePoisoningTitle = "Alert: Name poisoning from {SOURCE_IP}";
        public const string DefaultNamePoisoningMessage =
            "tcpTrigger caught {SOURCE_IP} answering a lookup for {LOOKUP_NAME}, a name that doesn't exist.\r\n"
            + "Hostname: {SOURCE_HOSTNAME|Unknown}\r\n"
            + "OS guess: {SOURCE_OS_GUESS}\r\n"
            + "Answered with: {ANSWERED_ADDRESS}";
        public const string DefaultNamePoisoningBody =
            "{\r\n"
            + "  \"sensor\": \"{SENSOR_NAME}\",\r\n"
            + "  \"source\": \"{SOURCE_IP}\",\r\n"
            + "  \"hostname\": \"{SOURCE_HOSTNAME}\",\r\n"
            + "  \"lookup_name\": \"{LOOKUP_NAME}\",\r\n"
            + "  \"answered_address\": \"{ANSWERED_ADDRESS}\",\r\n"
            + "  \"count\": {DETECTION_COUNT},\r\n"
            + "  \"log\": \"{DETECTION_LOG}\"\r\n"
            + "}";

        public NotificationWebhook()
        {
            Type = NotificationType.Webhook;
            Name = "Send webhook";
            RateLimitMinutes = DefaultRateLimitMinutes;
            WaitSeconds = DefaultWaitSeconds;
        }

        public WebhookPlatform Platform { get; set; }

        // Some platforms can send through a bot instead of a webhook URL. A bot needs its token and the channel ID.
        public WebhookSendMethod SendMethod { get; set; }
        public string Token { get; set; }
        public string ChannelId { get; set; }

        // Whether the platform can send through a bot.
        public static bool CanUseBot(WebhookPlatform platform)
        {
            return platform == WebhookPlatform.Slack
                || platform == WebhookPlatform.Discord
                || platform == WebhookPlatform.Webex;
        }

        public string Url { get; set; }

        // Used by every platform except Custom. The title is optional.
        public string Title { get; set; }
        public string Message { get; set; }

        // Used by the Custom platform: the JSON request body, and any headers to send with it.
        public string Body { get; set; }
        public List<KeyValuePair<string, string>> Headers { get; set; } = new List<KeyValuePair<string, string>>();

        // Used for name poisoning detections, which are sent in their own messages.
        public string NamePoisoningTitle { get; set; }
        public string NamePoisoningMessage { get; set; }
        public string NamePoisoningBody { get; set; }

        public int RateLimitMinutes { get; set; }
        public int WaitSeconds { get; set; }
    }
}
