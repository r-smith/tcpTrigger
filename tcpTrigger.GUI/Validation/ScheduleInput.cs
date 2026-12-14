using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace tcpTrigger.GUI.Validation
{
    // Reads, writes, and describes ignore rule schedules. In the configuration, a schedule is a list of day names, such
    // as "monday,tuesday", and a range of whole hours, such as "09:00-17:00". Reads them the same way the service does.
    internal static class ScheduleInput
    {
        // Day names as written in the configuration, in DayOfWeek order (Sunday is 0).
        private static readonly string[] s_dayNames =
        {
            "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"
        };

        // Day names shown in the app. English, like the rest of the app, rather than the region's language.
        private static readonly DateTimeFormatInfo s_dayNameFormat = CultureInfo.InvariantCulture.DateTimeFormat;

        // Reads a schedule from the configuration. `days` has one entry per day, indexed by DayOfWeek. `start` is 0 to 23,
        // and `end` is 1 to 24, where 24 is midnight. Returns false if the days or hours can't be read.
        public static bool TryParse(string daysText, string hoursText, out bool[] days, out int start, out int end)
        {
            days = new bool[7];
            start = 0;
            end = 0;
            if (daysText == null || !TryParseHours(hoursText, out start, out end))
            {
                return false;
            }

            bool hasDay = false;
            foreach (string entry in daysText.Split(','))
            {
                string name = entry.Trim().ToLowerInvariant();
                if (name.Length == 0)
                {
                    continue;
                }

                int day = Array.IndexOf(s_dayNames, name);
                if (day < 0)
                {
                    return false;
                }
                days[day] = true;
                hasDay = true;
            }
            return hasDay;
        }

        // The days for the configuration, such as "monday,tuesday", in week order from Monday.
        public static string FormatDays(bool[] days)
        {
            return string.Join(",", WeekOrder(DayOfWeek.Monday)
                .Where(day => days[(int)day])
                .Select(day => s_dayNames[(int)day]));
        }

        // The hours for the configuration, such as "09:00-17:00". An end of 24 is written as "24:00".
        public static string FormatHours(int start, int end)
        {
            return $"{start:00}:00-{end:00}:00";
        }

        // The days of the week, starting with the region's first day of the week.
        public static IEnumerable<DayOfWeek> WeekOrder()
        {
            return WeekOrder(CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek);
        }

        // A day's short name, such as "Mon", and its full name, such as "Monday".
        public static string ShortDayName(DayOfWeek day) => s_dayNameFormat.AbbreviatedDayNames[(int)day];
        public static string DayName(DayOfWeek day) => s_dayNameFormat.DayNames[(int)day];

        // An hour in the region's time format, such as "6:00 PM" or "18:00".
        public static string FormatHour(int hour)
        {
            return DateTime.Today.AddHours(hour).ToString("t");
        }

        // Describes the schedule, such as "Monday to Friday, 9:00 AM to 5:00 PM".
        public static string Describe(bool[] days, int start, int end)
        {
            return DescribeDays(days, DayName, "every day") + ", " + DescribeHours(start, end, true);
        }

        // The badge for a schedule as written in the configuration, such as "Mon to Fri, 9:00 AM to 5:00 PM". Shorter
        // than Describe: short day names, and an overnight range doesn't say "the next day". Null if the rule has no
        // schedule, or has one that can't be read.
        public static string BadgeText(string daysText, string hoursText)
        {
            if (!TryParse(daysText, hoursText, out bool[] days, out int start, out int end))
            {
                return null;
            }
            return DescribeDays(days, ShortDayName, "Every day") + ", " + DescribeHours(start, end, false);
        }

        // True if the rule has a schedule that can't be read. The service doesn't use the rule.
        public static bool IsUnreadable(string daysText, string hoursText)
        {
            return (daysText != null || hoursText != null) && !TryParse(daysText, hoursText, out _, out _, out _);
        }

        // Such as "every day", "Saturday and Sunday", "Monday to Friday", or "Sunday to Thursday and Saturday", with each
        // day named by `dayName`. Three or more days in a row, in the region's week order, are shown as a range.
        private static string DescribeDays(bool[] days, Func<DayOfWeek, string> dayName, string everyDay)
        {
            List<DayOfWeek> week = WeekOrder().ToList();
            if (week.All(day => days[(int)day]))
            {
                return everyDay;
            }

            // Split the chosen days into runs of days in a row.
            List<List<DayOfWeek>> runs = new List<List<DayOfWeek>>();
            List<DayOfWeek> run = null;
            foreach (DayOfWeek day in week)
            {
                if (!days[(int)day])
                {
                    run = null;
                    continue;
                }
                if (run == null)
                {
                    run = new List<DayOfWeek>();
                    runs.Add(run);
                }
                run.Add(day);
            }

            // A run that ends the week carries on into one that starts it, if together they make a range. For example,
            // in a week that starts on Sunday, Friday, Saturday, and Sunday are one run.
            if (runs.Count > 1 && days[(int)week[0]] && days[(int)week[6]]
                && runs[0].Count + runs[runs.Count - 1].Count >= 3)
            {
                runs[runs.Count - 1].AddRange(runs[0]);
                runs.RemoveAt(0);
            }

            // Runs of three or more days are shown as a range. Shorter runs list each day.
            List<string> parts = new List<string>();
            foreach (List<DayOfWeek> dayRun in runs)
            {
                if (dayRun.Count >= 3)
                {
                    parts.Add(dayName(dayRun[0]) + " to " + dayName(dayRun[dayRun.Count - 1]));
                }
                else
                {
                    parts.AddRange(dayRun.Select(dayName));
                }
            }

            if (parts.Count == 1)
            {
                return parts[0];
            }
            if (parts.Count == 2)
            {
                return parts[0] + " and " + parts[1];
            }
            return string.Join(", ", parts.Take(parts.Count - 1)) + ", and " + parts[parts.Count - 1];
        }

        // Such as "all day", "9:00 AM to 5:00 PM", "6:00 PM to midnight", or "10:00 PM to 2:00 AM the next day".
        // Without `sayNextDay`, an overnight range leaves out "the next day".
        private static string DescribeHours(int start, int end, bool sayNextDay)
        {
            if (start == 0 && end == 24)
            {
                return "all day";
            }
            if (end == 24)
            {
                return FormatHour(start) + " to midnight";
            }

            string text = FormatHour(start) + " to " + FormatHour(end);
            return end < start && sayNextDay ? text + " the next day" : text;
        }

        private static IEnumerable<DayOfWeek> WeekOrder(DayOfWeek firstDay)
        {
            return Enumerable.Range(0, 7).Select(offset => (DayOfWeek)(((int)firstDay + offset) % 7));
        }

        // Reads a range of whole hours in 24-hour time, such as "09:00-17:00". The start is 00:00 to 23:00. An end of
        // 00:00 or 24:00 is midnight. The start and end can't be the same, but 00:00-24:00 is the whole day.
        private static bool TryParseHours(string text, out int start, out int end)
        {
            start = 0;
            end = 0;
            string[] parts = text?.Split('-');
            if (parts == null
                || parts.Length != 2
                || !TryParseHour(parts[0], out start)
                || !TryParseHour(parts[1], out end)
                || start == 24
                || start == end)
            {
                return false;
            }

            if (end == 0)
            {
                end = 24;
            }
            return true;
        }

        // Reads a whole hour such as "9:00" or "09:00", from 00:00 to 24:00.
        private static bool TryParseHour(string text, out int hour)
        {
            hour = 0;
            string[] parts = text.Trim().Split(':');
            return parts.Length == 2
                && parts[1] == "00"
                && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hour)
                && hour <= 24;
        }
    }
}
