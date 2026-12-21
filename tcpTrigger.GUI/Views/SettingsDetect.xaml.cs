using System;
using System.Windows;
using System.Windows.Controls;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Views
{
    public partial class SettingsDetect : UserControl
    {
        private readonly ServiceConfig _config;

        // Raised when the user changes any setting on this page.
        public event EventHandler Changed;

        public SettingsDetect(ServiceConfig config)
        {
            InitializeComponent();

            _config = config;
            ApplySettingsToGUI();

            UdpRuleAdded.Content = $"Added the ignore rule \"{ExpectedUdpTrafficRule.Name}\" for UDP ports "
                + $"{string.Join(", ", ExpectedUdpTrafficRule.Ports)}. You can change it on the Ignore tab.";
        }

        // Whether name poisoning is checked, including before it's saved.
        public bool IsNamePoisoningChecked => DetectNamePoisoning.IsChecked == true;

        // Shared by the TCP, ICMP and name poisoning inputs. UDP has its own handler, DetectUdp_Click.
        private void Input_Changed(object sender, RoutedEventArgs e)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        // Turning UDP on adds the expected UDP traffic rule, unless it's already there. Turning
        // it off removes the rule again, as long as the user hasn't changed it.
        private void DetectUdp_Click(object sender, RoutedEventArgs e)
        {
            IgnoreRule rule = ExpectedUdpTrafficRule.Find(_config.IgnoreRules);
            if (DetectUdp.IsChecked == true)
            {
                if (rule == null)
                {
                    _config.IgnoreRules.Add(ExpectedUdpTrafficRule.Create());
                    UdpRuleAdded.Visibility = Visibility.Visible;
                }
            }
            else
            {
                if (rule != null && ExpectedUdpTrafficRule.IsUnchanged(rule))
                {
                    _config.IgnoreRules.Remove(rule);
                }
                UdpRuleAdded.Visibility = Visibility.Collapsed;
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void ApplySettingsToGUI()
        {
            DetectIcmp.IsChecked = _config.IsDetectIcmpEnabled;
            DetectTcp.IsChecked = _config.IsDetectTcpEnabled;
            DetectUdp.IsChecked = _config.IsDetectUdpEnabled;
            DetectNamePoisoning.IsChecked = _config.IsDetectNamePoisoningEnabled;
            NamePoisoningLookupName.Text = _config.NamePoisoningLookupName;
            NamePoisoningMinInterval.Text = _config.NamePoisoningMinIntervalMinutes.ToString();
            NamePoisoningMaxInterval.Text = _config.NamePoisoningMaxIntervalMinutes.ToString();

            if (_config.HasConvertedPortLists)
            {
                PortListsConverted.Visibility = Visibility.Visible;
            }
        }

        // Checks the name poisoning settings, when name poisoning is checked.
        public ValidationOutcome ValidateInputs()
        {
            if (DetectNamePoisoning.IsChecked != true)
            {
                return ValidationOutcome.ValidResult;
            }

            if (!NamePoisoningInput.IsValidLookupName(NamePoisoningLookupName.Text))
            {
                return ValidationOutcome.Invalid(
                    "Please enter a name to look up for name poisoning. It can have letters, numbers and hyphens, "
                    + "up to 63 characters, and can't start or end with a hyphen.",
                    NamePoisoningLookupName);
            }
            if (!NamePoisoningInput.IsValidInterval(NamePoisoningMinInterval.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often to look up the name, from {NamePoisoningInput.MinIntervalMinutes} "
                    + $"to {NamePoisoningInput.MaxIntervalMinutes} minutes.",
                    NamePoisoningMinInterval);
            }
            if (!NamePoisoningInput.IsValidInterval(NamePoisoningMaxInterval.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often to look up the name, from {NamePoisoningInput.MinIntervalMinutes} "
                    + $"to {NamePoisoningInput.MaxIntervalMinutes} minutes.",
                    NamePoisoningMaxInterval);
            }
            if (int.Parse(NamePoisoningMaxInterval.Text) < int.Parse(NamePoisoningMinInterval.Text))
            {
                return ValidationOutcome.Invalid(
                    "The second number of minutes for name poisoning lookups can't be smaller than the first.",
                    NamePoisoningMaxInterval);
            }
            return ValidationOutcome.ValidResult;
        }

        // ValidateInputs has already checked the name poisoning settings when it's checked. When it's not,
        // only valid intervals are kept.
        public void UpdateSettings()
        {
            _config.IsDetectIcmpEnabled = DetectIcmp.IsChecked == true;
            _config.IsDetectTcpEnabled = DetectTcp.IsChecked == true;
            _config.IsDetectUdpEnabled = DetectUdp.IsChecked == true;
            _config.IsDetectNamePoisoningEnabled = DetectNamePoisoning.IsChecked == true;
            _config.NamePoisoningLookupName = NamePoisoningLookupName.Text.Trim();
            if (NamePoisoningInput.IsValidInterval(NamePoisoningMinInterval.Text)
                && NamePoisoningInput.IsValidInterval(NamePoisoningMaxInterval.Text))
            {
                _config.NamePoisoningMinIntervalMinutes = int.Parse(NamePoisoningMinInterval.Text);
                _config.NamePoisoningMaxIntervalMinutes = Math.Max(_config.NamePoisoningMinIntervalMinutes, int.Parse(NamePoisoningMaxInterval.Text));
            }
        }
    }
}
