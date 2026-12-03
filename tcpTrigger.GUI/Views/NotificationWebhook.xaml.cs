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

        // Variables that can go in the name poison title, message, and request body.
        private static readonly string[] s_namePoisonVariables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}", "{DESTINATION_IP}",
            "{DESTINATION_MAC}", "{LOOKUP_NAME}", "{ANSWERED_ADDRESS}", "{DETECTION_COUNT}", "{DETECTION_LOG}"
        };

        // Shown when the request body or the name poison request body isn't valid JSON.
        private static readonly string s_invalidBodyText =
            $"The request body isn't valid JSON.{Environment.NewLine}{Environment.NewLine}"
            + "Check that each variable that holds text is inside quotes, such as \"{SOURCE_HOSTNAME}\", "
            + "and that there's a comma between each value.";

        // The text box a clicked variable goes into: the title, the message, or the request body, whichever
        // had the focus last.
        private TextBox _variableTarget;

        // Whether name poisoning is checked on the Detect page. If it is, the name poison message can be
        // edited and is checked.
        private readonly bool _isNamePoisonEnabled;

        public NotificationWebhook(bool isNamePoisonEnabled)
        {
            InitializeComponent();
            _isNamePoisonEnabled = isNamePoisonEnabled;
            SetUpVariables();
            DataContext = new Models.NotificationWebhook { IsEnabled = true };
            Title.Text = Models.NotificationWebhook.DefaultTitle;
            Message.Text = Models.NotificationWebhook.DefaultMessage;
            Body.Text = Models.NotificationWebhook.DefaultBody;
            NamePoisonTitle.Text = Models.NotificationWebhook.DefaultNamePoisonTitle;
            NamePoisonMessage.Text = Models.NotificationWebhook.DefaultNamePoisonMessage;
            NamePoisonBody.Text = Models.NotificationWebhook.DefaultNamePoisonBody;
            UpdateForPlatform();
        }

        public NotificationWebhook(Models.NotificationWebhook notification, bool isNamePoisonEnabled)
        {
            InitializeComponent();
            _isNamePoisonEnabled = isNamePoisonEnabled;
            SetUpVariables();
            DataContext = notification;
            Url.Password = notification.Url;
            Headers.Text = WebhookInput.FormatHeaders(notification.Headers);

            // Only the chosen platform's text is saved. The other boxes start with the defaults, in case the
            // platform is changed.
            if (notification.Platform == WebhookPlatform.Custom)
            {
                Title.Text = Models.NotificationWebhook.DefaultTitle;
                Message.Text = Models.NotificationWebhook.DefaultMessage;
                Body.Text = notification.Body;
                NamePoisonTitle.Text = Models.NotificationWebhook.DefaultNamePoisonTitle;
                NamePoisonMessage.Text = Models.NotificationWebhook.DefaultNamePoisonMessage;
                NamePoisonBody.Text = notification.NamePoisonBody;
            }
            else
            {
                Title.Text = notification.Title;
                Message.Text = notification.Message;
                Body.Text = Models.NotificationWebhook.DefaultBody;
                NamePoisonTitle.Text = notification.NamePoisonTitle;
                NamePoisonMessage.Text = notification.NamePoisonMessage;
                NamePoisonBody.Text = Models.NotificationWebhook.DefaultNamePoisonBody;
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
            MessageForRow.Visibility = _isNamePoisonEnabled ? Visibility.Visible : Visibility.Collapsed;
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

        // Switches between the connection and name poison messages.
        private void MessageFor_Checked(object sender, RoutedEventArgs e)
        {
            // Skip the check made while the form is created, before the rest of it exists.
            if (VariableList == null)
            {
                return;
            }
            UpdateVariables();
        }

        // Shows the help for the chosen platform, and points the variables at the boxes that are shown.
        private void UpdateForPlatform()
        {
            WebhookPlatform platform = GetSelectedPlatform();
            PlatformHelp.Content = GetPlatformHelp(platform);
            VariableList.Hint = platform == WebhookPlatform.Custom
                ? "Click a variable to insert it into the request body."
                : "Click a variable to insert it into the title or message, whichever you used last.";
            UpdateVariables();
        }

        // Shows the variables for the chosen message, and points them at a box that's shown. A title that
        // had the focus keeps it.
        private void UpdateVariables()
        {
            bool isNamePoison = MessageForNamePoison.IsChecked == true;
            VariableList.Variables = isNamePoison ? s_namePoisonVariables : s_variables;

            if (GetSelectedPlatform() == WebhookPlatform.Custom)
            {
                _variableTarget = isNamePoison ? NamePoisonBody : Body;
            }
            else if (isNamePoison)
            {
                if (_variableTarget != NamePoisonTitle)
                {
                    _variableTarget = NamePoisonMessage;
                }
            }
            else if (_variableTarget != Title)
            {
                _variableTarget = Message;
            }
        }

        // Returns where to get the webhook URL for the platform, and anything else to know about it.
        private static string GetPlatformHelp(WebhookPlatform platform)
        {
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
                        + "since anyone who knows it can read the messages.";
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
            if (PlatformCustom.IsSelected)
            {
                return WebhookPlatform.Custom;
            }
            return WebhookPlatform.MicrosoftTeams;
        }

        // A password box's built-in scroller takes the mouse wheel even when there's nothing to
        // scroll, which stops the window from scrolling. Pass the wheel on to the parent instead.
        private void PasswordBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            PasswordBox passwordBox = (PasswordBox)sender;
            e.Handled = true;
            MouseWheelEventArgs args = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = MouseWheelEvent,
                Source = passwordBox
            };
            ((UIElement)passwordBox.Parent).RaiseEvent(args);
        }

        // Sends a test message to the webhook, and shows the result. Custom sends the request body, with sample
        // values in place of the variables.
        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            ValidationOutcome validation = ValidateSendInputs();
            if (!validation.IsValid)
            {
                window.ShowErrorDialog(validation);
                return;
            }

            // Read the form now. The send runs on a background thread, which can't read it.
            WebhookPlatform platform = GetSelectedPlatform();
            string url = Url.Password.Trim();
            string body = WebhookInput.GetSampleBody(Body.Text);
            List<KeyValuePair<string, string>> headers = WebhookInput.ParseHeaders(Headers.Text, out _);
            string title = "tcpTrigger test message";
            string message = $"This is a test message from tcpTrigger on {Environment.MachineName}.";

            // Keep the button's width while it shows the shorter "Sending..." text.
            object buttonContent = TestButton.Content;
            double buttonMinWidth = TestButton.MinWidth;
            TestButton.MinWidth = TestButton.ActualWidth;
            TestButton.Content = "Sending...";
            TestButton.IsEnabled = false;
            try
            {
                await Task.Run(() => SendTest(platform, url, title, message, body, headers));
                window.ShowMessage("Test message sent", GetTestSentText(platform));
            }
            catch (Exception ex)
            {
                window.ShowMessage("Test message failed", ex.Message, ex.Message);
            }
            finally
            {
                TestButton.Content = buttonContent;
                TestButton.MinWidth = buttonMinWidth;
                TestButton.IsEnabled = true;
            }
        }

        private static void SendTest(WebhookPlatform platform, string url, string title, string message, string body, List<KeyValuePair<string, string>> headers)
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
                    WebhookSender.SendNtfy(url, title, message);
                    break;
                case WebhookPlatform.Custom:
                    WebhookSender.SendCustom(url, body, headers);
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
                notification.Url = Url.Password.Trim();
                notification.Title = Title.Text;
                notification.Message = Message.Text;
                notification.Body = Body.Text;
                notification.Headers = WebhookInput.ParseHeaders(Headers.Text, out _) ?? new List<KeyValuePair<string, string>>();
                notification.NamePoisonTitle = NamePoisonTitle.Text;
                notification.NamePoisonMessage = NamePoisonMessage.Text;
                notification.NamePoisonBody = NamePoisonBody.Text;

                // ValidateInputs has already checked that these are valid numbers.
                if (int.TryParse(RateLimitSeconds.Text, out int rateLimit))
                {
                    notification.RateLimitSeconds = rateLimit;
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

            ValidationOutcome sendValidation = ValidateSendInputs();
            if (!sendValidation.IsValid)
            {
                return sendValidation;
            }

            // A box that fails is shown first, so it can get the focus.
            bool isCustom = GetSelectedPlatform() == WebhookPlatform.Custom;
            if (!isCustom && string.IsNullOrWhiteSpace(Message.Text))
            {
                MessageForConnections.IsChecked = true;
                return ValidationOutcome.Invalid("Please enter a message to send for notifications.", Message);
            }

            if (_isNamePoisonEnabled && !isCustom && string.IsNullOrWhiteSpace(NamePoisonMessage.Text))
            {
                MessageForNamePoison.IsChecked = true;
                return ValidationOutcome.Invalid("Please enter a message to send for name poison detections.", NamePoisonMessage);
            }

            if (_isNamePoisonEnabled && isCustom && string.IsNullOrWhiteSpace(NamePoisonBody.Text))
            {
                MessageForNamePoison.IsChecked = true;
                return ValidationOutcome.Invalid("Please enter a request body to send for name poison detections.", NamePoisonBody);
            }

            ValidationOutcome templateValidation = ValidateTemplates(isCustom);
            if (!templateValidation.IsValid)
            {
                return templateValidation;
            }

            if (_isNamePoisonEnabled && isCustom && !WebhookInput.IsValidBody(NamePoisonBody.Text))
            {
                MessageForNamePoison.IsChecked = true;
                return ValidationOutcome.Invalid(s_invalidBodyText, NamePoisonBody);
            }

            if (!EmailInput.IsValidRateLimit(RateLimitSeconds.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often a message can be sent, between {EmailInput.MinRateLimitSeconds} and {EmailInput.MaxRateLimitSeconds} seconds.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is one message every {Models.NotificationWebhook.DefaultRateLimitSeconds} seconds.",
                    RateLimitSeconds);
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

        // Checks the inputs needed to send: the URL, and for Custom, the request body.
        // Checks the boxes the platform uses for mistakes, such as an unknown variable or a block with no end:
        // the title and message, or for Custom the request body. The name poison ones are only checked when name
        // poisoning is checked.
        private ValidationOutcome ValidateTemplates(bool isCustom)
        {
            List<(TextBox Box, string Field, RadioButton Message)> templates = new List<(TextBox, string, RadioButton)>();
            if (isCustom)
            {
                templates.Add((Body, "request body", MessageForConnections));
            }
            else
            {
                templates.Add((Title, "title", MessageForConnections));
                templates.Add((Message, "message", MessageForConnections));
            }

            if (_isNamePoisonEnabled && isCustom)
            {
                templates.Add((NamePoisonBody, "name poison request body", MessageForNamePoison));
            }
            else if (_isNamePoisonEnabled)
            {
                templates.Add((NamePoisonTitle, "name poison title", MessageForNamePoison));
                templates.Add((NamePoisonMessage, "name poison message", MessageForNamePoison));
            }

            foreach ((TextBox box, string field, RadioButton message) in templates)
            {
                ValidationOutcome outcome = ValidateTemplate(box, field, message);
                if (!outcome.IsValid)
                {
                    return outcome;
                }
            }
            return ValidationOutcome.ValidResult;
        }

        // Checks one box for mistakes. If it has one, its message is shown first, so the box can get the focus.
        private static ValidationOutcome ValidateTemplate(TextBox box, string field, RadioButton message)
        {
            string mistake = TemplateInput.FindBatchMistake(box.Text, field);
            if (mistake == null)
            {
                return ValidationOutcome.ValidResult;
            }

            message.IsChecked = true;
            return ValidationOutcome.Invalid(mistake, box);
        }

        private ValidationOutcome ValidateSendInputs()
        {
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

                if (string.IsNullOrWhiteSpace(Body.Text))
                {
                    MessageForConnections.IsChecked = true;
                    return ValidationOutcome.Invalid("Please enter a request body to send for notifications.", Body);
                }

                ValidationOutcome templateValidation = ValidateTemplate(Body, "request body", MessageForConnections);
                if (!templateValidation.IsValid)
                {
                    return templateValidation;
                }

                if (!WebhookInput.IsValidBody(Body.Text))
                {
                    MessageForConnections.IsChecked = true;
                    return ValidationOutcome.Invalid(s_invalidBodyText, Body);
                }
            }

            return ValidationOutcome.ValidResult;
        }
    }
}
