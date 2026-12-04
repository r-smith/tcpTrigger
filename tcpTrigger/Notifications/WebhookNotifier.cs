using System;
using System.Collections.Generic;
using System.Net;

namespace tcpTrigger
{
    // Sends the messages for webhook notifications.
    internal static class WebhookNotifier
    {
        // Sends the notification's message for a batch of detections. Errors are logged, not thrown.
        public static void Send(NotificationWebhook webhook, IPAddress sourceIp, List<PacketHeader> detections)
        {
            try
            {
                SendMessage(webhook, sourceIp, detections);

                Logger.Write(
                    "A webhook notification was sent."
                    + $"{Environment.NewLine}{Environment.NewLine}"
                    + $"Notification: {webhook.Name}{Environment.NewLine}"
                    + $"Platform: {GetPlatformName(webhook.Platform)}{Environment.NewLine}"
                    + $"Server: {GetHost(GetUrl(webhook))}{Environment.NewLine}"
                    + $"Source: {sourceIp?.ToString() ?? "Multiple sources"}{Environment.NewLine}"
                    + $"Detections: {detections.Count}",
                    Logger.EventCode.WebhookSent);
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    "tcpTrigger failed to send the webhook notification."
                    + $"{Environment.NewLine}{Environment.NewLine}"
                    + $"Notification: {webhook.Name}{Environment.NewLine}"
                    + $"Platform: {GetPlatformName(webhook.Platform)}{Environment.NewLine}"
                    + $"Server: {GetHost(GetUrl(webhook))}"
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.WebhookSendFailed);
            }
        }

        // Returns the platform's name, for the event log.
        public static string GetPlatformName(WebhookPlatform platform)
        {
            switch (platform)
            {
                case WebhookPlatform.MicrosoftTeams:
                    return "Microsoft Teams";
                case WebhookPlatform.Slack:
                    return "Slack";
                case WebhookPlatform.Discord:
                    return "Discord";
                case WebhookPlatform.GoogleChat:
                    return "Google Chat";
                case WebhookPlatform.Ntfy:
                    return "ntfy";
                case WebhookPlatform.Webex:
                    return "Webex";
                default:
                    return "Custom";
            }
        }

        // Returns the URL the notification is sent to. A bot sends to its platform's API.
        public static string GetUrl(NotificationWebhook webhook)
        {
            if (!webhook.UsesBot)
            {
                return webhook.Url;
            }
            switch (webhook.Platform)
            {
                case WebhookPlatform.Slack:
                    return WebhookSender.SlackBotUrl;
                case WebhookPlatform.Discord:
                    return WebhookSender.GetDiscordBotUrl(webhook.ChannelId);
                default:
                    return WebhookSender.WebexBotUrl;
            }
        }

        // Returns the server in the webhook URL, for the event log. The rest of the URL isn't logged, since it
        // usually has the webhook's secret token.
        public static string GetHost(string url)
        {
            return Uri.TryCreate(url?.Trim(), UriKind.Absolute, out Uri uri) ? uri.Host : "(not a valid URL)";
        }

        // Fills in the variables and sends the message in the platform's format.
        // Name poison has its own title and message, or body, if they're set.
        private static void SendMessage(NotificationWebhook webhook, IPAddress sourceIp, List<PacketHeader> detections)
        {
            bool isNamePoison = detections[0].MatchType == PacketMatch.NamePoison;

            if (webhook.Platform == WebhookPlatform.Custom)
            {
                string template = isNamePoison && !string.IsNullOrEmpty(webhook.NamePoisonBody) ? webhook.NamePoisonBody : webhook.Body;

                // The values are escaped, so they're always valid inside the body's JSON strings.
                string body = UserVariableExpansion.GetExpandedString(template ?? string.Empty, sourceIp, detections, escapeJson: true);
                WebhookSender.SendCustom(webhook.Url, body, webhook.Headers);
                return;
            }

            bool useNamePoison = isNamePoison
                && !(string.IsNullOrEmpty(webhook.NamePoisonTitle) && string.IsNullOrEmpty(webhook.NamePoisonMessage));
            string titleTemplate = useNamePoison ? webhook.NamePoisonTitle : webhook.Title;
            string messageTemplate = useNamePoison ? webhook.NamePoisonMessage : webhook.Message;
            string title = UserVariableExpansion.GetExpandedString(titleTemplate ?? string.Empty, sourceIp, detections);
            string message = UserVariableExpansion.GetExpandedString(messageTemplate ?? string.Empty, sourceIp, detections);
            switch (webhook.Platform)
            {
                case WebhookPlatform.MicrosoftTeams:
                    WebhookSender.SendTeams(webhook.Url, title, message);
                    break;
                case WebhookPlatform.Slack when webhook.UsesBot:
                    WebhookSender.SendSlackBot(webhook.Token, webhook.ChannelId, title, message);
                    break;
                case WebhookPlatform.Slack:
                    WebhookSender.SendSlack(webhook.Url, title, message);
                    break;
                case WebhookPlatform.Discord when webhook.UsesBot:
                    WebhookSender.SendDiscordBot(webhook.Token, webhook.ChannelId, title, message);
                    break;
                case WebhookPlatform.Discord:
                    WebhookSender.SendDiscord(webhook.Url, title, message);
                    break;
                case WebhookPlatform.GoogleChat:
                    WebhookSender.SendGoogleChat(webhook.Url, title, message);
                    break;
                case WebhookPlatform.Ntfy:
                    WebhookSender.SendNtfy(webhook.Url, webhook.Token, title, message);
                    break;
                case WebhookPlatform.Webex when webhook.UsesBot:
                    WebhookSender.SendWebexBot(webhook.Token, webhook.ChannelId, title, message);
                    break;
                case WebhookPlatform.Webex:
                    WebhookSender.SendWebex(webhook.Url, title, message);
                    break;
            }
        }
    }
}
