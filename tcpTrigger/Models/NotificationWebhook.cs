using System.Collections.Generic;

namespace tcpTrigger
{
    // Posts a message to a webhook for each batch of detections.
    internal class NotificationWebhook : BatchedNotification
    {
        public const int DefaultRateLimitMinutes = 5;
        public const int DefaultWaitSeconds = 30;

        public NotificationWebhook()
        {
            Name = "Send webhook";
            RateLimitMinutes = DefaultRateLimitMinutes;
            WaitSeconds = DefaultWaitSeconds;
        }

        public WebhookPlatform Platform { get; set; }

        // Some platforms can send through a bot instead of a webhook URL. A bot needs its token and the channel ID.
        public WebhookSendMethod SendMethod { get; set; }
        public string Token { get; set; }
        public string ChannelId { get; set; }

        // Whether the notification is sent through a bot.
        public bool UsesBot => SendMethod == WebhookSendMethod.Bot && CanUseBot(Platform);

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
    }
}
