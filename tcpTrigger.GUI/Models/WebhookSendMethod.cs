namespace tcpTrigger.GUI.Models
{
    // How a webhook notification is sent: to a webhook URL, or through a bot with its token and a channel ID.
    public enum WebhookSendMethod
    {
        Webhook,
        Bot
    }
}
