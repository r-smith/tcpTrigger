using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Views
{
    public partial class NotificationSyslog : UserControl, INotificationHandler
    {
        public NotificationSyslog()
        {
            InitializeComponent();
            DataContext = new Models.NotificationSyslog { IsEnabled = true };
        }

        public NotificationSyslog(Models.NotificationSyslog notification)
        {
            InitializeComponent();
            DataContext = notification;
            ProtocolTcp.IsSelected = notification.Protocol == SyslogProtocol.Tcp;
            SelectFacility(notification.Facility);
        }

        // Selects the facility in the list. Each item's text is the facility's name in lowercase, such as local0.
        private void SelectFacility(SyslogFacility facility)
        {
            string name = facility.ToString().ToLowerInvariant();
            foreach (ComboBoxItem item in Facility.Items)
            {
                if ((string)item.Content == name)
                {
                    item.IsSelected = true;
                    return;
                }
            }
        }

        private SyslogFacility GetSelectedFacility()
        {
            ComboBoxItem item = (ComboBoxItem)Facility.SelectedItem;
            return (SyslogFacility)Enum.Parse(typeof(SyslogFacility), (string)item.Content, true);
        }

        // Sends a test message to the syslog server, and shows the result.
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
            string server = Server.Text.Trim();
            int port = int.Parse(Port.Text.Trim());
            bool useTcp = ProtocolTcp.IsSelected;
            int facility = (int)GetSelectedFacility();
            string message = "{\"message\":\"This is a test message from tcpTrigger.\"}";

            // Keep the button's width while it shows the shorter "Sending..." text.
            object buttonContent = TestButton.Content;
            double buttonMinWidth = TestButton.MinWidth;
            TestButton.MinWidth = TestButton.ActualWidth;
            TestButton.Content = "Sending...";
            TestButton.IsEnabled = false;
            try
            {
                if (useTcp)
                {
                    await Task.Run(() => SyslogSender.SendTcp(server, port, facility, "test", DateTime.Now, message));
                }
                else
                {
                    await Task.Run(() => SyslogSender.SendUdp(server, port, facility, "test", DateTime.Now, message));
                }
                string protocol = useTcp ? "TCP" : "UDP";
                window.ShowMessage(
                    "Test message sent",
                    $"The test message was sent to {server}:{port} over {protocol}. Check your syslog server to see it.");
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
            Server.Text = Server.Text.Trim();
            Port.Text = Port.Text.Trim();

            // Inputs without a binding.
            if (DataContext is Models.NotificationSyslog notification)
            {
                notification.Protocol = ProtocolTcp.IsSelected ? SyslogProtocol.Tcp : SyslogProtocol.Udp;
                notification.Facility = GetSelectedFacility();
            }

            // The bindings are explicit, so copy the inputs now.
            EnabledState.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateSource();
            FriendlyName.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Server.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Port.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        public ValidationOutcome ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(FriendlyName.Text))
            {
                return ValidationOutcome.Invalid("Please enter a notification name.", FriendlyName);
            }

            return ValidateSendInputs();
        }

        // Checks the inputs needed to send: the server and port.
        private ValidationOutcome ValidateSendInputs()
        {
            if (string.IsNullOrWhiteSpace(Server.Text))
            {
                return ValidationOutcome.Invalid("Please enter the address of the syslog server to send detections to.", Server);
            }

            if (!PortList.IsValidPort(Port.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter a valid port number.{Environment.NewLine}{Environment.NewLine}"
                    + "Syslog usually uses port 514.",
                    Port);
            }

            return ValidationOutcome.ValidResult;
        }
    }
}
