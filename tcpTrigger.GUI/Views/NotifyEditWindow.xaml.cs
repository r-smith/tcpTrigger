using System.Windows;
using tcpTrigger.GUI.Models;

namespace tcpTrigger.GUI.Views
{
    public partial class NotifyEditWindow : EditorWindow
    {
        private readonly Notification _selectedNotification;
        private INotificationHandler _currentControl;

        // Whether name poisoning is checked on the Detect page. Passed on to the editors.
        private readonly bool _isNamePoisoningEnabled;

        public NotifyEditWindow(Notification notification, bool isNamePoisoningEnabled)
        {
            InitializeComponent();
            _selectedNotification = notification;
            _isNamePoisoningEnabled = isNamePoisoningEnabled;
            ApplyNotificationToGUI();
        }

        private void ApplyNotificationToGUI()
        {
            switch (_selectedNotification)
            {
                case Models.NotificationEmail n:
                    NotificationTypeText.Text = "Email";
                    _currentControl = new NotificationEmail(n, _isNamePoisoningEnabled);
                    NotificationEntryControl.Content = _currentControl;
                    break;
                case Models.NotificationWebhook n:
                    NotificationTypeText.Text = "Webhook";
                    _currentControl = new NotificationWebhook(n, _isNamePoisoningEnabled);
                    NotificationEntryControl.Content = _currentControl;
                    break;
                case Models.NotificationCommand n:
                    NotificationTypeText.Text = "Command";
                    _currentControl = new NotificationCommand(n);
                    NotificationEntryControl.Content = _currentControl;
                    break;
                case Models.NotificationLogFile n:
                    NotificationTypeText.Text = "Log file";
                    _currentControl = new NotificationLogFile(n);
                    NotificationEntryControl.Content = _currentControl;
                    break;
                case Models.NotificationSyslog n:
                    NotificationTypeText.Text = "Syslog";
                    _currentControl = new NotificationSyslog(n);
                    NotificationEntryControl.Content = _currentControl;
                    break;
                default:
                    break;
            }
        }

        private void OK_Click(object sender, RoutedEventArgs e)
        {
            ValidationOutcome validation = _currentControl.ValidateInputs();

            if (validation.IsValid)
            {
                _currentControl.UpdateNotificationData();
                DialogResult = true;
            }
            else
            {
                ShowErrorDialog(validation);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            ShowDeleteDialog(_selectedNotification);
        }
    }
}
