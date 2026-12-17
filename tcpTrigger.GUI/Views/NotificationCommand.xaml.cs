using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Validation;
using tcpTrigger.GUI.Views.Controls;

namespace tcpTrigger.GUI.Views
{
    public partial class NotificationCommand : UserControl, INotificationHandler
    {
        // Variables that can go in the arguments when the command runs for every detection.
        private static readonly string[] s_variables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_PORT}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}",
            "{DESTINATION_IP}", "{DESTINATION_PORT}", "{DESTINATION_HOSTNAME}", "{DESTINATION_MAC}",
            "{DETECTION_TYPE}", "{PROTOCOL}", "{TCP_FLAGS}", "{ICMP_TYPE}", "{TTL}", "{TIMESTAMP}",
            "{LOOKUP_NAME}", "{ANSWERED_ADDRESS}"
        };

        // Variables that can go in the arguments when the command is grouped by source IP.
        private static readonly string[] s_groupedBySourceVariables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}", "{DESTINATION_IP}",
            "{DESTINATION_MAC}", "{DESTINATION_SERVICES}", "{DETECTION_TYPE}", "{DETECTION_COUNT}",
            "{LOOKUP_NAME}", "{ANSWERED_ADDRESS}"
        };

        // Help for the Run choice, shown from the help icon and given to screen readers.
        private static readonly string s_runHelp =
            "Every detection: runs the command right away, each time a source connects or probes. A port scan can run it "
            + "thousands of times."
            + Environment.NewLine + Environment.NewLine
            + "Grouped by source IP: collects a source's detections for the wait time, then runs the command once for all "
            + "of them. It runs again if the source comes back, within the rate limit.";

        public NotificationCommand()
        {
            InitializeComponent();
            DataContext = new Models.NotificationCommand { IsEnabled = true };
            SetUpVariables();
            ShowRunHelp();
        }

        public NotificationCommand(Models.NotificationCommand notification)
        {
            InitializeComponent();
            DataContext = notification;
            SetUpVariables();
            ShowRunHelp();
            if (notification.Frequency == CommandFrequency.GroupedBySource)
            {
                RunGroupedBySource.IsChecked = true;
            }
        }

        private void SetUpVariables()
        {
            ShowVariables();
            VariableList.VariableClicked += (sender, variable) => VariablePicker.InsertInto(Arguments, variable);
        }

        // The help icon next to Run explains the two choices. Screen readers get it from the choice itself.
        private void ShowRunHelp()
        {
            RunHelp.ToolTip = new ToolTip { Content = s_runHelp, Style = (Style)FindResource("HelpToolTip") };
            AutomationProperties.SetHelpText(RunChoice, s_runHelp);
        }

        // Shows the variables for how often the command runs.
        private void ShowVariables()
        {
            if (RunGroupedBySource.IsChecked == true)
            {
                VariableList.Variables = s_groupedBySourceVariables;
                VariableList.Hint = "Click a variable to insert it. Each one is replaced with details of the source's detections.";
            }
            else
            {
                VariableList.Variables = s_variables;
                VariableList.Hint = "Click a variable to insert it. Each one is replaced with details of the detection.";
            }
        }

        private void Run_Checked(object sender, RoutedEventArgs e)
        {
            // Skip the check made while the form is created, before the rest of it exists.
            if (VariableList == null)
            {
                return;
            }
            ShowVariables();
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
            Models.NotificationCommand notification = (Models.NotificationCommand)DataContext;
            notification.Frequency = RunGroupedBySource.IsChecked == true ? CommandFrequency.GroupedBySource : CommandFrequency.EveryDetection;
            if (notification.Frequency == CommandFrequency.GroupedBySource)
            {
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
            Path.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Arguments.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "Choose a program",
                Filter = "Programs and scripts (*.exe;*.bat;*.cmd)|*.exe;*.bat;*.cmd|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                Path.Text = dialog.FileName;
            }
        }

        public ValidationOutcome ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(FriendlyName.Text))
            {
                return ValidationOutcome.Invalid("Please enter a notification name.", FriendlyName);
            }

            if (!PathInput.IsValidFilePath(Path.Text))
            {
                return ValidationOutcome.Invalid("Please enter a valid path name.", Path);
            }

            // Grouped by source IP uses the email variables, without {DETECTION_LOG}.
            bool isGroupedBySource = RunGroupedBySource.IsChecked == true;
            string mistake = isGroupedBySource
                ? TemplateInput.FindSingleLineMistake(Arguments.Text, "arguments")
                : TemplateInput.FindCommandMistake(Arguments.Text, "arguments");
            if (mistake != null)
            {
                return ValidationOutcome.Invalid(mistake, Arguments);
            }

            if (isGroupedBySource && !EmailInput.IsValidRateLimit(RateLimitMinutes.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often the command can run, between {EmailInput.MinRateLimitMinutes} and {EmailInput.MaxRateLimitMinutes} minutes.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is once every {Models.NotificationCommand.DefaultRateLimitMinutes} minutes.",
                    RateLimitMinutes);
            }

            if (isGroupedBySource && !EmailInput.IsValidWaitSeconds(WaitSeconds.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how long to collect detections before running, between {EmailInput.MinWaitSeconds} and {EmailInput.MaxWaitSeconds} seconds.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is {Models.NotificationCommand.DefaultWaitSeconds} seconds.",
                    WaitSeconds);
            }

            return ValidationOutcome.ValidResult;
        }
    }
}
