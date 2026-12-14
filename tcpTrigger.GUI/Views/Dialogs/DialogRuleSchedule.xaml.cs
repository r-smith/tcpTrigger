using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Views.Dialogs
{
    // Sets when an ignore rule is active and when it expires, in the editor's dialog overlay. Active hours and expiry
    // times are whole hours. The editor keeps the schedule when OK is selected, and saves it with the rule.
    public partial class DialogRuleSchedule : UserControl
    {
        // The expiry choices between Never and Custom. Each sets the expiry this far from now, rounded up to the next
        // hour.
        private static readonly (string Text, TimeSpan Span)[] s_presets =
        {
            ("1 hour", TimeSpan.FromHours(1)),
            ("8 hours", TimeSpan.FromHours(8)),
            ("1 day", TimeSpan.FromDays(1)),
            ("1 week", TimeSpan.FromDays(7)),
            ("2 weeks", TimeSpan.FromDays(14)),
            ("30 days", TimeSpan.FromDays(30))
        };

        private const int AlwaysIndex = 0;
        private const int CertainTimesIndex = 1;
        private const int NeverIndex = 0;
        private static readonly int s_customIndex = s_presets.Length + 1;

        // A new schedule starts as Monday to Friday, 9 AM to 5 PM.
        private const string DefaultDays = "monday,tuesday,wednesday,thursday,friday";
        private const string DefaultHours = "09:00-17:00";

        // The day buttons, indexed by DayOfWeek.
        private readonly ToggleButton[] _dayButtons = new ToggleButton[7];

        // Set once the dialog is built. The inputs raise change events while they're being filled in.
        private readonly bool _isReady;

        // True if the rule's schedule couldn't be read, until any choice changes. The result line says so.
        private bool _isScheduleUnreadable;

        public event EventHandler OkClick;
        public event EventHandler CancelClick;

        // The rule's current expiry, or null if it never expires, and its schedule as written in the configuration, or
        // null if it has none. A rule with an expiry opens on Custom, showing it.
        public DialogRuleSchedule(DateTime? expires, string scheduleDays, string scheduleHours)
        {
            InitializeComponent();

            // Active hours
            ActiveChoice.Items.Add(new ComboBoxItem { Content = "Always" });
            ActiveChoice.Items.Add(new ComboBoxItem { Content = "Certain days and hours" });
            foreach (DayOfWeek day in ScheduleInput.WeekOrder())
            {
                ToggleButton button = new ToggleButton { Content = ScheduleInput.ShortDayName(day) };
                AutomationProperties.SetName(button, ScheduleInput.DayName(day));
                button.Checked += Schedule_Changed;
                button.Unchecked += Schedule_Changed;
                DayButtons.Children.Add(button);
                _dayButtons[(int)day] = button;
            }
            // Hours in the region's time format, such as "6:00 PM" or "18:00". The end list runs 1:00 to midnight.
            for (int hour = 0; hour < 24; hour++)
            {
                StartHour.Items.Add(new ComboBoxItem { Content = ScheduleInput.FormatHour(hour) });
            }
            for (int hour = 1; hour <= 24; hour++)
            {
                EndHour.Items.Add(new ComboBoxItem { Content = hour == 24 ? "Midnight" : ScheduleInput.FormatHour(hour) });
            }

            // A rule without a schedule, or with one that can't be read, starts the choices at the default.
            bool hasSchedule = scheduleDays != null || scheduleHours != null;
            if (!ScheduleInput.TryParse(scheduleDays, scheduleHours, out bool[] days, out int start, out int end))
            {
                _isScheduleUnreadable = hasSchedule;
                ScheduleInput.TryParse(DefaultDays, DefaultHours, out days, out start, out end);
            }
            foreach (DayOfWeek day in Enum.GetValues(typeof(DayOfWeek)))
            {
                _dayButtons[(int)day].IsChecked = days[(int)day];
            }
            StartHour.SelectedIndex = start;
            EndHour.SelectedIndex = end - 1;
            ActiveChoice.SelectedIndex = hasSchedule ? CertainTimesIndex : AlwaysIndex;

            // Expiry
            ExpiryChoice.Items.Add(new ComboBoxItem { Content = "Never" });
            foreach ((string Text, TimeSpan Span) preset in s_presets)
            {
                ExpiryChoice.Items.Add(new ComboBoxItem { Content = preset.Text });
            }
            ExpiryChoice.Items.Add(new ComboBoxItem { Content = "Custom" });
            for (int hour = 0; hour < 24; hour++)
            {
                HourList.Items.Add(new ComboBoxItem { Content = ScheduleInput.FormatHour(hour) });
            }

            // Custom starts with the current expiry, or with this time tomorrow.
            DateTime custom = expires ?? RoundUpToHour(DateTime.Now.AddDays(1));
            DateText.Text = custom.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture);
            HourList.SelectedIndex = custom.Hour;
            ExpiryChoice.SelectedIndex = expires.HasValue ? s_customIndex : NeverIndex;

            _isReady = true;
            UpdateResult();

            // Move keyboard focus into the dialog, away from the inputs behind it.
            Loaded += (sender, e) => ActiveChoice.Focus();
        }

        // The chosen schedule, set when OK is selected. Both are null if the rule is always active.
        public string ScheduleDays { get; private set; }
        public string ScheduleHours { get; private set; }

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

        // Gets the chosen days and hours, or nulls for Always. Returns false, with the reason, if they can't be used.
        private bool TryGetSchedule(out bool[] days, out int start, out int end, out string error)
        {
            days = _dayButtons.Select(button => button.IsChecked == true).ToArray();
            start = StartHour.SelectedIndex;
            end = EndHour.SelectedIndex + 1;
            error = null;
            if (ActiveChoice.SelectedIndex == AlwaysIndex)
            {
                days = null;
                return true;
            }
            if (!days.Contains(true))
            {
                error = "Choose at least one day.";
                return false;
            }
            if (start == end)
            {
                error = "Choose different hours for the start and end.";
                return false;
            }
            return true;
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

        // Shows the fields for the current choices, and when the rule is active and expires. Clears any error from OK.
        private void UpdateResult()
        {
            bool isCertainTimes = ActiveChoice.SelectedIndex == CertainTimesIndex;
            Visibility scheduleVisibility = isCertainTimes ? Visibility.Visible : Visibility.Collapsed;
            DaysLabel.Visibility = scheduleVisibility;
            DaysGroup.Visibility = scheduleVisibility;
            HoursLabel.Visibility = scheduleVisibility;
            HoursFields.Visibility = scheduleVisibility;

            bool isCustom = ExpiryChoice.SelectedIndex == s_customIndex;
            CustomLabel.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;
            CustomFields.Visibility = isCustom ? Visibility.Visible : Visibility.Collapsed;

            if (_isScheduleUnreadable)
            {
                ShowError("The rule's schedule couldn't be read. Choose its days and hours, then select OK.");
                return;
            }

            ResultText.ClearValue(TextBlock.ForegroundProperty);
            ResultText.Inlines.Clear();
            if (!TryGetSchedule(out bool[] days, out int start, out int end, out _)
                || !TryGetExpiry(out DateTime? expires, out _))
            {
                return;
            }

            // Only what's set gets a line. The choices above already show Always and Never.
            if (days == null && !expires.HasValue)
            {
                ResultText.Inlines.Add(new Run("The rule is always active and never expires."));
                return;
            }

            if (days != null)
            {
                ResultText.Inlines.Add(new Run($"The rule is active {ScheduleInput.Describe(days, start, end)}."));
            }

            if (expires.HasValue)
            {
                if (days != null)
                {
                    ResultText.Inlines.Add(new LineBreak());
                }

                // In the warning color, so it stands apart from the active hours.
                string expiry = expires.Value <= DateTime.Now
                    ? $"The rule expired {FormatTime(expires.Value)}."
                    : $"The rule expires {FormatTime(expires.Value)}.";
                ResultText.Inlines.Add(new Run(expiry) { Foreground = (Brush)FindResource("WarningBadge.Foreground") });
            }
        }

        // The error takes the result line's place, so the dialog doesn't grow.
        private void ShowError(string error)
        {
            ResultText.Text = error;
            ResultText.Foreground = (Brush)FindResource("ErrorBadge.Foreground");
        }

        // All of the inputs share this handler.
        private void Schedule_Changed(object sender, RoutedEventArgs e)
        {
            if (!_isReady)
            {
                return;
            }
            _isScheduleUnreadable = false;
            UpdateResult();
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            if (!TryGetSchedule(out bool[] days, out int start, out int end, out string error)
                || !TryGetExpiry(out DateTime? expires, out error))
            {
                ShowError(error);
                return;
            }

            // Every day, all day is the same as Always, so it's saved as no schedule.
            if (days != null && days.All(isActive => isActive) && start == 0 && end == 24)
            {
                days = null;
            }

            ScheduleDays = days == null ? null : ScheduleInput.FormatDays(days);
            ScheduleHours = days == null ? null : ScheduleInput.FormatHours(start, end);
            Expires = expires;
            OkClick?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelClick?.Invoke(this, EventArgs.Empty);
        }
    }
}
