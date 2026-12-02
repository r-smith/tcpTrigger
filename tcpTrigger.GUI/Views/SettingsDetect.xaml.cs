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
                + $"{string.Join(", ", ExpectedUdpTrafficRule.Ports)}. You can change it on the Ignore page.";
        }

        // Whether name poisoning is checked, including before it's saved.
        public bool IsNamePoisonChecked => DetectNamePoison.IsChecked == true;

        // Shared by the ICMP, TCP and name poison inputs. UDP has its own handler, DetectUdp_Click.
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
            DetectNamePoison.IsChecked = _config.IsDetectNamePoisonEnabled;
            NamePoisonLookupName.Text = _config.NamePoisonLookupName;
            NamePoisonMinInterval.Text = _config.NamePoisonMinIntervalMinutes.ToString();
            NamePoisonMaxInterval.Text = _config.NamePoisonMaxIntervalMinutes.ToString();

            if (_config.HasConvertedPortLists)
            {
                PortListsConverted.Visibility = Visibility.Visible;
            }
        }

        // Checks the name poison settings, when name poisoning is checked.
        public ValidationOutcome ValidateInputs()
        {
            if (DetectNamePoison.IsChecked != true)
            {
                return ValidationOutcome.ValidResult;
            }

            if (!NamePoisonInput.IsValidLookupName(NamePoisonLookupName.Text))
            {
                return ValidationOutcome.Invalid(
                    "Please enter a name to look up for name poisoning. It can have letters, numbers and hyphens, "
                    + "up to 63 characters, and can't start or end with a hyphen.",
                    NamePoisonLookupName);
            }
            if (!NamePoisonInput.IsValidInterval(NamePoisonMinInterval.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often to look up the name, from {NamePoisonInput.MinIntervalMinutes} "
                    + $"to {NamePoisonInput.MaxIntervalMinutes} minutes.",
                    NamePoisonMinInterval);
            }
            if (!NamePoisonInput.IsValidInterval(NamePoisonMaxInterval.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often to look up the name, from {NamePoisonInput.MinIntervalMinutes} "
                    + $"to {NamePoisonInput.MaxIntervalMinutes} minutes.",
                    NamePoisonMaxInterval);
            }
            if (int.Parse(NamePoisonMaxInterval.Text) < int.Parse(NamePoisonMinInterval.Text))
            {
                return ValidationOutcome.Invalid(
                    "The second number of minutes for name poisoning lookups can't be smaller than the first.",
                    NamePoisonMaxInterval);
            }
            return ValidationOutcome.ValidResult;
        }

        // ValidateInputs has already checked the name poison settings when it's checked. When it's not,
        // only valid intervals are kept.
        public void UpdateSettings()
        {
            _config.IsDetectIcmpEnabled = DetectIcmp.IsChecked == true;
            _config.IsDetectTcpEnabled = DetectTcp.IsChecked == true;
            _config.IsDetectUdpEnabled = DetectUdp.IsChecked == true;
            _config.IsDetectNamePoisonEnabled = DetectNamePoison.IsChecked == true;
            _config.NamePoisonLookupName = NamePoisonLookupName.Text.Trim();
            if (NamePoisonInput.IsValidInterval(NamePoisonMinInterval.Text)
                && NamePoisonInput.IsValidInterval(NamePoisonMaxInterval.Text))
            {
                _config.NamePoisonMinIntervalMinutes = int.Parse(NamePoisonMinInterval.Text);
                _config.NamePoisonMaxIntervalMinutes = Math.Max(_config.NamePoisonMinIntervalMinutes, int.Parse(NamePoisonMaxInterval.Text));
            }
        }
    }
}
