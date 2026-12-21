using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Validation;
using tcpTrigger.GUI.Views.Controls;

namespace tcpTrigger.GUI.Views
{
    public partial class NotificationWebhook : UserControl, INotificationHandler
    {
        // Variables that can go in the title, message, and request body.
        private static readonly string[] s_variables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}", "{DESTINATION_IP}",
            "{DESTINATION_MAC}", "{DESTINATION_SERVICES}", "{DETECTION_TYPE}", "{DETECTION_COUNT}", "{DETECTION_LOG}"
        };

        // Variables that can go in the name poisoning title, message, and request body.
        private static readonly string[] s_namePoisoningVariables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}", "{DESTINATION_IP}",
            "{DESTINATION_MAC}", "{LOOKUP_NAME}", "{ANSWERED_ADDRESS}", "{DETECTION_COUNT}", "{DETECTION_LOG}"
        };

        // Shown when the request body or the name poisoning request body isn't valid JSON.
        private static readonly string s_invalidBodyText =
            $"The request body isn't valid JSON.{Environment.NewLine}{Environment.NewLine}"
            + "Check that each variable that holds text is inside quotes, such as \"{SOURCE_HOSTNAME}\", "
            + "and that there's a comma between each value.";

        // The text box a clicked variable goes into: the title, the message, or the request body, whichever
        // had the focus last.
        private TextBox _variableTarget;

        // Whether name poisoning is checked on the Detect page. If it is, the name poisoning message can be
        // edited and is checked.
        private readonly bool _isNamePoisoningEnabled;

        public NotificationWebhook(bool isNamePoisoningEnabled)
        {
            InitializeComponent();
            _isNamePoisoningEnabled = isNamePoisoningEnabled;
            SetUpVariables();
            DataContext = new Models.NotificationWebhook { IsEnabled = true };
            Title.Text = Models.NotificationWebhook.DefaultTitle;
            Message.Text = Models.NotificationWebhook.DefaultMessage;
            Body.Text = Models.NotificationWebhook.DefaultBody;
            NamePoisoningTitle.Text = Models.NotificationWebhook.DefaultNamePoisoningTitle;
            NamePoisoningMessage.Text = Models.NotificationWebhook.DefaultNamePoisoningMessage;
            NamePoisoningBody.Text = Models.NotificationWebhook.DefaultNamePoisoningBody;
            UpdateForPlatform();
        }

        public NotificationWebhook(Models.NotificationWebhook notification, bool isNamePoisoningEnabled)
        {
            InitializeComponent();
            _isNamePoisoningEnabled = isNamePoisoningEnabled;
            SetUpVariables();
            DataContext = notification;
            Url.Password = notification.Url;
            Token.Password = notification.Token;
            ChannelId.Text = notification.ChannelId;
            SendWithBot.IsChecked = notification.SendMethod == WebhookSendMethod.Bot;
            Headers.Text = WebhookInput.FormatHeaders(notification.Headers);

            // Only the chosen platform's text is saved. The other boxes start with the defaults, in case the
            // platform is changed.
            if (notification.Platform == WebhookPlatform.Custom)
            {
                Title.Text = Models.NotificationWebhook.DefaultTitle;
                Message.Text = Models.NotificationWebhook.DefaultMessage;
                Body.Text = notification.Body;
                NamePoisoningTitle.Text = Models.NotificationWebhook.DefaultNamePoisoningTitle;
                NamePoisoningMessage.Text = Models.NotificationWebhook.DefaultNamePoisoningMessage;
                NamePoisoningBody.Text = notification.NamePoisoningBody;
            }
            else
            {
                Title.Text = notification.Title;
                Message.Text = notification.Message;
                Body.Text = Models.NotificationWebhook.DefaultBody;
                NamePoisoningTitle.Text = notification.NamePoisoningTitle;
                NamePoisoningMessage.Text = notification.NamePoisoningMessage;
                NamePoisoningBody.Text = Models.NotificationWebhook.DefaultNamePoisoningBody;
            }

            switch (notification.Platform)
            {
                case WebhookPlatform.Slack:
                    PlatformSlack.IsSelected = true;
                    break;
                case WebhookPlatform.Discord:
                    PlatformDiscord.IsSelected = true;
                    break;
                case WebhookPlatform.GoogleChat:
                    PlatformGoogleChat.IsSelected = true;
                    break;
                case WebhookPlatform.Ntfy:
                    PlatformNtfy.IsSelected = true;
                    break;
                case WebhookPlatform.Webex:
                    PlatformWebex.IsSelected = true;
                    break;
                case WebhookPlatform.Custom:
                    PlatformCustom.IsSelected = true;
                    break;
                default:
                    PlatformMicrosoftTeams.IsSelected = true;
                    break;
            }
            UpdateForPlatform();
        }

        private void SetUpVariables()
        {
            _variableTarget = Message;
            VariableList.Variables = s_variables;
            VariableList.VariableClicked += (sender, variable) => VariablePicker.InsertInto(_variableTarget, variable);
            MessageForRow.Visibility = _isNamePoisoningEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private void VariableTarget_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            _variableTarget = (TextBox)sender;
        }

        private void Platform_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Skip the selection made while the form is created, before the rest of it exists.
            // The constructors update the form once it's ready.
            if (VariableList == null)
            {
                return;
            }
            UpdateForPlatform();
        }

        // Switches between sending to a webhook URL and sending through a bot.
        private void SendMethod_Checked(object sender, RoutedEventArgs e)
        {
            // Skip the check made while the form is created, before the rest of it exists.
            if (VariableList == null)
            {
                return;
            }
            UpdateForPlatform();
        }

        // Switches between the connection and name poisoning messages.
        private void MessageFor_Checked(object sender, RoutedEventArgs e)
        {
            // Skip the check made while the form is created, before the rest of it exists.
            if (VariableList == null)
            {
                return;
            }
            UpdateVariables();
        }

        // The URL, token, or headers changed.
        private void Connection_Changed(object sender, RoutedEventArgs e)
        {
            UpdateUnencryptedWarning();
        }

        // Shows a warning when the URL uses http and the request carries ntfy's access token or Custom's headers,
        // since they're then sent unencrypted. A bot always uses its platform's https address.
        private void UpdateUnencryptedWarning()
        {
            WebhookPlatform platform = GetSelectedPlatform();
            bool isHttp = GetSelectedSendMethod() == WebhookSendMethod.Webhook
                && Url.Password.Trim().StartsWith("http://", StringComparison.OrdinalIgnoreCase);

            string secret = null;
            if (isHttp && platform == WebhookPlatform.Ntfy && Token.Password.Trim().Length > 0)
            {
                secret = "the access token is";
            }
            else if (isHttp && platform == WebhookPlatform.Custom && Headers.Text.Trim().Length > 0)
            {
                secret = "the headers are";
            }

            UnencryptedWarning.Content = $"This URL uses http, so {secret} sent unencrypted. Use https if the server supports it.";
            UnencryptedWarning.Visibility = secret != null ? Visibility.Visible : Visibility.Collapsed;
        }

        // Shows the help for the chosen platform, and points the variables at the boxes that are shown.
        private void UpdateForPlatform()
        {
            WebhookPlatform platform = GetSelectedPlatform();
            bool usesBot = GetSelectedSendMethod() == WebhookSendMethod.Bot;
            SendMethodRow.Visibility = Models.NotificationWebhook.CanUseBot(platform) ? Visibility.Visible : Visibility.Collapsed;
            UrlRow.Visibility = usesBot ? Visibility.Collapsed : Visibility.Visible;
            bool isNtfy = platform == WebhookPlatform.Ntfy;
            TokenRow.Visibility = usesBot || isNtfy ? Visibility.Visible : Visibility.Collapsed;
            TokenLabel.Text = isNtfy ? "Access token" : "Bot token";
            Token.Placeholder = isNtfy ? "(optional)" : null;
            ChannelIdRow.Visibility = usesBot ? Visibility.Visible : Visibility.Collapsed;
            ChannelIdLabel.Text = platform == WebhookPlatform.Webex ? "Room ID" : "Channel ID";
            PlatformHelp.Content = GetPlatformHelp(platform, usesBot);
            UpdateUnencryptedWarning();
            VariableList.Hint = platform == WebhookPlatform.Custom
                ? "Click a variable to insert it into the request body."
                : "Click a variable to insert it into the title or message, whichever you used last.";
            UpdateVariables();
        }

        // Shows the variables for the chosen message, and points them at a box that's shown. A title that
        // had the focus keeps it.
        private void UpdateVariables()
        {
            bool isNamePoisoning = MessageForNamePoisoning.IsChecked == true;
            VariableList.Variables = isNamePoisoning ? s_namePoisoningVariables : s_variables;

            if (GetSelectedPlatform() == WebhookPlatform.Custom)
            {
                _variableTarget = isNamePoisoning ? NamePoisoningBody : Body;
            }
            else if (isNamePoisoning)
            {
                if (_variableTarget != NamePoisoningTitle)
                {
                    _variableTarget = NamePoisoningMessage;
                }
            }
            else if (_variableTarget != Title)
            {
                _variableTarget = Message;
            }
        }

        // Returns where to get the webhook URL or bot settings for the platform, and anything else to know about it.
        private static string GetPlatformHelp(WebhookPlatform platform, bool usesBot)
        {
            if (usesBot && platform == WebhookPlatform.Slack)
            {
                return "In Slack, create an app, add the chat:write scope under OAuth & Permissions, and install the app. "
                    + "Copy its Bot User OAuth Token, which starts with xoxb-. Add the app to the channel, and copy the "
                    + "channel ID from the bottom of the channel's details.";
            }
            if (usesBot && platform == WebhookPlatform.Discord)
            {
                return "In the Discord Developer Portal, create an application and copy the token from its Bot page. Under "
                    + "OAuth2, use the URL Generator with the bot scope and the Send Messages permission to add the bot to "
                    + "your server. Turn on Developer Mode in Discord, then right-click the channel and choose Copy Channel "
                    + "ID. Messages longer than 2,000 characters are cut short.";
            }
            if (usesBot && platform == WebhookPlatform.Webex)
            {
                return "Create a bot at developer.webex.com and copy its access token. Add the bot to the space, then find the "
                    + "space's room ID with List Rooms on developer.webex.com.";
            }

            switch (platform)
            {
                case WebhookPlatform.MicrosoftTeams:
                    return "In the Teams channel, open Workflows and choose \"Send webhook alerts to a channel\". Copy the URL it "
                        + "gives you. Messages are posted by the Workflows bot, and stop if the workflow's owner leaves your organization.";
                case WebhookPlatform.Slack:
                    return "In Slack, create an app with Incoming Webhooks turned on, and add a webhook for the channel. "
                        + "Mattermost and Rocket.Chat webhooks also work here.";
                case WebhookPlatform.Discord:
                    return "In the channel's settings, choose Integrations, then Webhooks, then New Webhook, and copy its URL. "
                        + "Messages longer than 2,000 characters are cut short.";
                case WebhookPlatform.GoogleChat:
                    return "In the Google Chat space, choose Apps & integrations, then Webhooks, and add a webhook. Copy its URL.";
                case WebhookPlatform.Ntfy:
                    return "Use your topic's URL, such as https://ntfy.sh/your-topic. Choose a topic name that's hard to guess, "
                        + "since anyone who knows it can read the messages. If the topic needs sign-in, add an access token "
                        + "from the Account page of the ntfy web app.";
                case WebhookPlatform.Webex:
                    return "In Webex, connect the Incoming Webhooks app from the Webex App Hub. Name the webhook, choose a space, "
                        + "and copy its URL.";
                default:
                    return "tcpTrigger sends a POST request with the body below, as JSON. Use this for services that aren't "
                        + "listed, or for your own scripts.";
            }
        }

        // Returns the selected platform.
        private WebhookPlatform GetSelectedPlatform()
        {
            if (PlatformSlack.IsSelected)
            {
                return WebhookPlatform.Slack;
            }
            if (PlatformDiscord.IsSelected)
            {
                return WebhookPlatform.Discord;
            }
            if (PlatformGoogleChat.IsSelected)
            {
                return WebhookPlatform.GoogleChat;
            }
            if (PlatformNtfy.IsSelected)
            {
                return WebhookPlatform.Ntfy;
            }
            if (PlatformWebex.IsSelected)
            {
                return WebhookPlatform.Webex;
            }
            if (PlatformCustom.IsSelected)
            {
                return WebhookPlatform.Custom;
            }
            return WebhookPlatform.MicrosoftTeams;
        }

        // Returns the selected send method. Platforms without bots always use a webhook.
        private WebhookSendMethod GetSelectedSendMethod()
        {
            return SendWithBot.IsChecked == true && Models.NotificationWebhook.CanUseBot(GetSelectedPlatform())
                ? WebhookSendMethod.Bot
                : WebhookSendMethod.Webhook;
        }

        // Sends a test message to the webhook, and shows the result. Custom sends the request body, with sample
        // values in place of the variables.
        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            // The test sends the message the switch shows: for connections or for name poisoning.
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            bool isNamePoisoning = MessageForNamePoisoning.IsChecked == true;
            ValidationOutcome validation = ValidateSendInputs();
            if (validation.IsValid)
            {
                validation = ValidateMessage(isNamePoisoning);
            }
            if (!validation.IsValid)
            {
                window.ShowErrorDialog(validation);
                return;
            }

            // Read the form now. The send runs on a background thread, which can't read it. The message has sample
            // values in place of its variables.
            WebhookPlatform platform = GetSelectedPlatform();
            bool usesBot = GetSelectedSendMethod() == WebhookSendMethod.Bot;
            string url = Url.Password.Trim();
            string token = Token.Password.Trim();
            string channelId = ChannelId.Text.Trim();
            List<KeyValuePair<string, string>> headers = WebhookInput.ParseHeaders(Headers.Text, out _);
            string body = WebhookInput.GetSampleBody((isNamePoisoning ? NamePoisoningBody : Body).Text);
            string title = TemplateInput.GetSampleText((isNamePoisoning ? NamePoisoningTitle : Title).Text);
            string message = TemplateInput.GetSampleText((isNamePoisoning ? NamePoisoningMessage : Message).Text);

            // Mark it as a test, so it isn't mistaken for a real detection.
            message = "[Test] " + message;
            if (!string.IsNullOrWhiteSpace(title))
            {
                title = "[Test] " + title;
            }

            // Keep the button's width while it shows the shorter "Sending..." text.
            object buttonContent = TestButton.Content;
            double buttonMinWidth = TestButton.MinWidth;
            TestButton.MinWidth = TestButton.ActualWidth;
            TestButton.Content = "Sending...";
            TestButton.IsEnabled = false;
            try
            {
                if (usesBot)
                {
                    await Task.Run(() => SendBotTest(platform, token, channelId, title, message));
                }
                else
                {
                    await Task.Run(() => SendTest(platform, url, token, title, message, body, headers));
                }
                window.ShowMessage("Test message sent", GetTestSentText(platform));
            }
            catch (Exception ex)
            {
                // WebhookSender leaves a redirect's address out of the message, since the service logs it and the address can
                // contain a token. A test send isn't logged, so show the address here.
                string text = ex.Data[WebhookSender.RedirectAddressKey] is string address
                    ? $"{ex.Message}{Environment.NewLine}{Environment.NewLine}Redirects to: {address}"
                    : ex.Message;
                window.ShowMessage("Test message failed", text, text);
            }
            finally
            {
                TestButton.Content = buttonContent;
                TestButton.MinWidth = buttonMinWidth;
                TestButton.IsEnabled = true;
            }
        }

        private static void SendTest(
            WebhookPlatform platform, string url, string token, string title, string message, string body, List<KeyValuePair<string, string>> headers)
        {
            switch (platform)
            {
                case WebhookPlatform.MicrosoftTeams:
                    WebhookSender.SendTeams(url, title, message);
                    break;
                case WebhookPlatform.Slack:
                    WebhookSender.SendSlack(url, title, message);
                    break;
                case WebhookPlatform.Discord:
                    WebhookSender.SendDiscord(url, title, message);
                    break;
                case WebhookPlatform.GoogleChat:
                    WebhookSender.SendGoogleChat(url, title, message);
                    break;
                case WebhookPlatform.Ntfy:
                    WebhookSender.SendNtfy(url, token, title, message);
                    break;
                case WebhookPlatform.Webex:
                    WebhookSender.SendWebex(url, title, message);
                    break;
                case WebhookPlatform.Custom:
                    WebhookSender.SendCustom(url, body, headers);
                    break;
            }
        }

        private static void SendBotTest(WebhookPlatform platform, string token, string channelId, string title, string message)
        {
            switch (platform)
            {
                case WebhookPlatform.Slack:
                    WebhookSender.SendSlackBot(token, channelId, title, message);
                    break;
                case WebhookPlatform.Discord:
                    WebhookSender.SendDiscordBot(token, channelId, title, message);
                    break;
                case WebhookPlatform.Webex:
                    WebhookSender.SendWebexBot(token, channelId, title, message);
                    break;
            }
        }

        // Teams accepts a message before its workflow posts it, so a failed post doesn't show up as an error here.
        private static string GetTestSentText(WebhookPlatform platform)
        {
            switch (platform)
            {
                case WebhookPlatform.MicrosoftTeams:
                    return $"Microsoft Teams accepted the test message. It can take a moment to appear in the channel.{Environment.NewLine}{Environment.NewLine}"
                        + "If it doesn't appear, check the workflow's run history in Power Automate.";
                case WebhookPlatform.Ntfy:
                    return "ntfy accepted the test message. Check the topic in your ntfy app.";
                case WebhookPlatform.Webex:
                    return "Webex accepted the test message. Check the space to see it.";
                case WebhookPlatform.Custom:
                    return "The webhook accepted the test request.";
                default:
                    return "The test message was sent. Check the channel to see it.";
            }
        }

        // Start with the name textbox selected.
        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            FriendlyName.Focus();
            FriendlyName.CaretIndex = FriendlyName.Text.Length;
        }

        // Copies the inputs into the new notification and returns it.
        public Notification GetNotificationData()
        {
            UpdateNotificationData();
            return (Notification)DataContext;
        }

        public void UpdateNotificationData()
        {
            // Inputs without a binding.
            if (DataContext is Models.NotificationWebhook notification)
            {
                notification.Platform = GetSelectedPlatform();
                notification.SendMethod = GetSelectedSendMethod();
                notification.Url = Url.Password.Trim();
                notification.Token = Token.Password.Trim();
                notification.ChannelId = ChannelId.Text.Trim();
                notification.Title = Title.Text;
                notification.Message = Message.Text;
                notification.Body = Body.Text;
                notification.Headers = WebhookInput.ParseHeaders(Headers.Text, out _) ?? new List<KeyValuePair<string, string>>();
                notification.NamePoisoningTitle = NamePoisoningTitle.Text;
                notification.NamePoisoningMessage = NamePoisoningMessage.Text;
                notification.NamePoisoningBody = NamePoisoningBody.Text;

                // ValidateInputs has already checked that these are valid numbers.
                if (int.TryParse(RateLimitMinutes.Text, out int rateLimit))
                {
                    notification.RateLimitMinutes = rateLimit;
                }
                if (int.TryParse(WaitSeconds.Text, out int seconds))
                {
                    notification.WaitSeconds = seconds;
                }
            }

            // The bindings are explicit, so copy the inputs now.
            EnabledState.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateSource();
            FriendlyName.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        public ValidationOutcome ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(FriendlyName.Text))
            {
                return ValidationOutcome.Invalid("Please enter a notification name.", FriendlyName);
            }

            ValidationOutcome validation = ValidateSendInputs();
            if (!validation.IsValid)
            {
                return validation;
            }

            validation = ValidateMessage(isNamePoisoning: false);
            if (!validation.IsValid)
            {
                return validation;
            }

            if (_isNamePoisoningEnabled)
            {
                validation = ValidateMessage(isNamePoisoning: true);
                if (!validation.IsValid)
                {
                    return validation;
                }
            }

            if (!EmailInput.IsValidRateLimit(RateLimitMinutes.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often a message can be sent, between {EmailInput.MinRateLimitMinutes} and {EmailInput.MaxRateLimitMinutes} minutes.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is one message every {Models.NotificationWebhook.DefaultRateLimitMinutes} minutes.",
                    RateLimitMinutes);
            }

            if (!EmailInput.IsValidWaitSeconds(WaitSeconds.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how long to collect detections before sending, between {EmailInput.MinWaitSeconds} and {EmailInput.MaxWaitSeconds} seconds.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is {Models.NotificationWebhook.DefaultWaitSeconds} seconds.",
                    WaitSeconds);
            }

            return ValidationOutcome.ValidResult;
        }

        // Checks what's needed to send anything: the bot token and channel ID for a bot, or the URL, and for Custom,
        // the headers.
        private ValidationOutcome ValidateSendInputs()
        {
            if (GetSelectedSendMethod() == WebhookSendMethod.Bot)
            {
                if (string.IsNullOrWhiteSpace(Token.Password))
                {
                    return ValidationOutcome.Invalid("Please enter the bot's access token.", Token);
                }
                if (string.IsNullOrWhiteSpace(ChannelId.Text))
                {
                    string channelName = GetSelectedPlatform() == WebhookPlatform.Webex ? "room ID" : "channel ID";
                    return ValidationOutcome.Invalid($"Please enter the {channelName} to send notifications to.", ChannelId);
                }
                return ValidationOutcome.ValidResult;
            }

            if (string.IsNullOrWhiteSpace(Url.Password))
            {
                return ValidationOutcome.Invalid("Please enter the webhook URL to send notifications to.", Url);
            }

            if (!WebhookSender.IsValidUrl(Url.Password))
            {
                return ValidationOutcome.Invalid("Please enter a valid webhook URL, starting with https:// or http://.", Url);
            }

            if (GetSelectedPlatform() == WebhookPlatform.Custom)
            {
                WebhookInput.ParseHeaders(Headers.Text, out string headersError);
                if (headersError != null)
                {
                    return ValidationOutcome.Invalid(headersError, Headers);
                }
            }

            return ValidationOutcome.ValidResult;
        }

        // Checks one message: for connections or for name poisoning. For Custom, that's the request body, which must be
        // valid JSON. For other platforms, it's the title, which is optional, and the message. Both are checked for
        // mistakes, such as an unknown variable or a block with no end.
        private ValidationOutcome ValidateMessage(bool isNamePoisoning)
        {
            RadioButton messageFor = isNamePoisoning ? MessageForNamePoisoning : MessageForConnections;
            string fieldPrefix = isNamePoisoning ? "name poisoning " : string.Empty;
            string sentFor = isNamePoisoning ? "name poisoning detections" : "notifications";

            if (GetSelectedPlatform() == WebhookPlatform.Custom)
            {
                TextBox body = isNamePoisoning ? NamePoisoningBody : Body;
                if (string.IsNullOrWhiteSpace(body.Text))
                {
                    return Invalid(messageFor, $"Please enter a request body to send for {sentFor}.", body);
                }

                string bodyMistake = TemplateInput.FindBatchMistake(body.Text, fieldPrefix + "request body");
                if (bodyMistake != null)
                {
                    return Invalid(messageFor, bodyMistake, body);
                }

                if (!WebhookInput.IsValidBody(body.Text))
                {
                    return Invalid(messageFor, s_invalidBodyText, body);
                }

                if (WebhookInput.HasLineBreakInString(body.Text))
                {
                    return Invalid(
                        messageFor,
                        $"The request body has a line break or tab inside quotes, which JSON doesn't allow.{Environment.NewLine}{Environment.NewLine}"
                        + "Write a line break as \\n and a tab as \\t, such as \"Line one\\nLine two\".",
                        body);
                }
                return ValidationOutcome.ValidResult;
            }

            TextBox title = isNamePoisoning ? NamePoisoningTitle : Title;
            TextBox message = isNamePoisoning ? NamePoisoningMessage : Message;
            if (string.IsNullOrWhiteSpace(message.Text))
            {
                return Invalid(messageFor, $"Please enter a message to send for {sentFor}.", message);
            }

            string titleMistake = TemplateInput.FindSingleLineMistake(title.Text, fieldPrefix + "title");
            if (titleMistake != null)
            {
                return Invalid(messageFor, titleMistake, title);
            }

            string messageMistake = TemplateInput.FindBatchMistake(message.Text, fieldPrefix + "message");
            if (messageMistake != null)
            {
                return Invalid(messageFor, messageMistake, message);
            }
            return ValidationOutcome.ValidResult;
        }

        // Shows the message the box belongs to, so the box can get the focus, and returns the problem.
        private static ValidationOutcome Invalid(RadioButton messageFor, string text, TextBox box)
        {
            messageFor.IsChecked = true;
            return ValidationOutcome.Invalid(text, box);
        }
    }
}
