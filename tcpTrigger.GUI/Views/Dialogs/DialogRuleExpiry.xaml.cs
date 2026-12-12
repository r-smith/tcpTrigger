using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using tcpTrigger.GUI.Configuration;

namespace tcpTrigger.GUI.Views.Dialogs
{
    // Sets when an ignore rule expires, in the editor's dialog overlay. Expiry times are on the hour. The editor keeps
    // the expiry when OK is selected, and saves it with the rule.
    public partial class DialogRuleExpiry : UserControl
    {
        // The choices between Never and Custom. Each sets the expiry this far from now, rounded up to the next hour.
        private static readonly (string Text, TimeSpan Span)[] s_presets =
        {
            ("1 hour", TimeSpan.FromHours(1)),
            ("8 hours", TimeSpan.FromHours(8)),
            ("1 day", TimeSpan.FromDays(1)),
            ("1 week", TimeSpan.FromDays(7)),
            ("2 weeks", TimeSpan.FromDays(14)),
            ("30 days", TimeSpan.FromDays(30))
        };

        private const int NeverIndex = 0;
        private static readonly int s_customIndex = s_presets.Length + 1;

        public event EventHandler OkClick;
        public event EventHandler CancelClick;

        // The rule's current expiry, or null if it never expires. A rule with an expiry opens on Custom, showing it.
        public DialogRuleExpiry(DateTime? expires)
        {
            InitializeComponent();

            ExpiryChoice.Items.Add(new ComboBoxItem { Content = "Never" });
            foreach ((string Text, TimeSpan Span) preset in s_presets)
            {
                ExpiryChoice.Items.Add(new ComboBoxItem { Content = preset.Text });
            }
            ExpiryChoice.Items.Add(new ComboBoxItem { Content = "Custom" });
            // Hours in the region's time format, such as "6:00 PM" or "18:00".
            for (int hour = 0; hour < 24; hour++)
            {
                HourList.Items.Add(new ComboBoxItem { Content = DateTime.Today.AddHours(hour).ToString("t") });
            }

            // Custom starts with the current expiry, or with this time tomorrow.
            DateTime custom = expires ?? RoundUpToHour(DateTime.Now.AddDays(1));
            DateText.Text = custom.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture);
            HourList.SelectedIndex = custom.Hour;
            ExpiryChoice.SelectedIndex = expires.HasValue ? s_customIndex : NeverIndex;

            // Move keyboard focus into the dialog, away from the inputs behind it.
            Loaded += (sender, e) => ExpiryChoice.Focus();
        }

        // The chosen expiry, set when OK is selected. Null if the rule never expires.
        public DateTime? Expires { get; private set; }

        // Such as "2026-12-31 at 6:00 PM", or "2026-12-31 at 18:00" in a region that uses 24-hour time. The date is
        // always year-month-day, like the date box.
        public static string FormatTime(DateTime time)
        {
            string date = time.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture);
            return date + " at " + time.ToString("t");
        }

        private static DateTime RoundUpToHour(DateTime time)
        {
            DateTime hour = new DateTime(time.Year, time.Month, time.Day, time.Hour, 0, 0, time.Kind);
            return hour < time ? hour.AddHours(1) : hour;
        }

        // Gets the expiry for the current choice. Returns false, with the reason, if the custom date isn't valid.
        private bool TryGetExpiry(out DateTime? expires, out string error)
        {
            expires = null;
            error = null;
            int index = ExpiryChoice.SelectedIndex;
            if (index == NeverIndex)
            {
                return true;
            }
            if (index == s_customIndex)
            {
                if (!DateTime.TryParseExact(DateText.Text.Trim(), ConfigNames.DateFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateTime date))
                {
                    error = "Enter the date as year-month-day, such as 2026-12-31.";
                    return false;
                }
                expires = DateTime.SpecifyKind(date, DateTimeKind.Local).AddHours(HourList.SelectedIndex);
                return true;
            }
            expires = RoundUpToHour(DateTime.Now.Add(s_presets[index - 1].Span));
            return true;
        }

        // Shows the custom fields for Custom only, and when the rule would expire. Clears any error from OK.
        private void UpdateResult()
        {
            bool isCustom = ExpiryChoice.SelectedIndex == s_customIndex;
            CustomLabel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            CustomFields.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            ResultText.ClearValue(TextBlock.ForegroundProperty);

            if (!TryGetExpiry(out DateTime? expires, out _))
            {
                ResultText.Text = "";
            }
            else if (!expires.HasValue)
            {
                ResultText.Text = "The rule never expires.";
            }
            else if (expires.Value <= DateTime.Now)
            {
                ResultText.Text = $"The rule expired {FormatTime(expires.Value)}.";
            }
            else
            {
                ResultText.Text = $"The rule expires {FormatTime(expires.Value)}.";
            }
        }

        private void ExpiryChoice_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateResult();
        }

        // The date box and hour list share this handler.
        private void Custom_Changed(object sender, RoutedEventArgs e)
        {
            // Changes made while the dialog is being built come before ExpiryChoice is filled in.
            if (ExpiryChoice.SelectedIndex >= 0)
            {
                UpdateResult();
            }
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            // The error takes the result line's place, so the dialog doesn't grow.
            if (!TryGetExpiry(out DateTime? expires, out string error))
            {
                ResultText.Text = error;
                ResultText.Foreground = (Brush)FindResource("ErrorBadge.Foreground");
                return;
            }
            Expires = expires;
            OkClick?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelClick?.Invoke(this, EventArgs.Empty);
        }
    }
}
