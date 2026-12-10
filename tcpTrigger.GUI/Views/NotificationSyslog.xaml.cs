using System;
using System.Globalization;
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
            ProtocolTls.IsSelected = notification.Protocol == SyslogProtocol.Tls;
            SelectFacility(notification.Facility);
        }

        private SyslogProtocol GetSelectedProtocol()
        {
            if (ProtocolTcp.IsSelected)
            {
                return SyslogProtocol.Tcp;
            }
            if (ProtocolTls.IsSelected)
            {
                return SyslogProtocol.Tls;
            }
            return SyslogProtocol.Udp;
        }

        // Changes the port to the one usually used with the new protocol, unless a different port was entered.
        private void Protocol_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Skip the selection made while the form is set up.
            if (!IsLoaded || e.RemovedItems.Count == 0 || e.AddedItems.Count == 0)
            {
                return;
            }

            string port = Port.Text.Trim();
            if (port.Length == 0 || port == GetUsualPort(e.RemovedItems[0]))
            {
                Port.Text = GetUsualPort(e.AddedItems[0]);
            }
        }

        // Returns the port usually used with a protocol.
        private string GetUsualPort(object protocolItem)
        {
            return protocolItem == ProtocolTls ? "6514" : Models.NotificationSyslog.DefaultPort;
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
            SyslogProtocol protocol = GetSelectedProtocol();
            int facility = (int)GetSelectedFacility();

            // The time makes each test message unique, so a syslog server that folds repeated messages into one
            // still shows every test.
            DateTime timestamp = DateTime.Now;
            string time = timestamp.ToString("yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            string message = $"{{\"time\":\"{time}\",\"message\":\"This is a test message from tcpTrigger.\"}}";

            // Keep the button's width while it shows the shorter "Sending..." text.
            object buttonContent = TestButton.Content;
            double buttonMinWidth = TestButton.MinWidth;
            TestButton.MinWidth = TestButton.ActualWidth;
            TestButton.Content = "Sending...";
            TestButton.IsEnabled = false;
            try
            {
                switch (protocol)
                {
                    case SyslogProtocol.Tcp:
                        await Task.Run(() => SyslogSender.SendTcp(server, port, facility, "test", timestamp, message));
                        break;
                    case SyslogProtocol.Tls:
                        await Task.Run(() => SyslogSender.SendTls(server, port, facility, "test", timestamp, message));
                        break;
                    default:
                        await Task.Run(() => SyslogSender.SendUdp(server, port, facility, "test", timestamp, message));
                        break;
                }
                window.ShowMessage(
                    "Test message sent",
                    $"The test message was sent to {server}:{port} over {protocol.ToString().ToUpperInvariant()}. "
                    + "Check your syslog server to see it.");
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
                notification.Protocol = GetSelectedProtocol();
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

            if (!PortList.IsValidServerPort(Port.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter a valid port number.{Environment.NewLine}{Environment.NewLine}"
                    + "Syslog usually uses port 514, or 6514 for TLS.",
                    Port);
            }

            return ValidationOutcome.ValidResult;
        }
    }
}
