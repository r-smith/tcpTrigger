using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using tcpTrigger.GUI.Models;

namespace tcpTrigger.GUI.Converters
{
    [ValueConversion(typeof(bool), typeof(Visibility))]
    internal sealed class BoolToVisibilityConverter : IValueConverter
    {
        public Visibility TrueValue { get; set; }
        public Visibility FalseValue { get; set; }

        public BoolToVisibilityConverter()
        {
            // Set defaults.
            TrueValue = Visibility.Visible;
            FalseValue = Visibility.Collapsed;
        }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (!(value is bool))
            {
                return null;
            }

            return (bool)value ? TrueValue : FalseValue;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (Equals(value, TrueValue))
            {
                return true;
            }
            if (Equals(value, FalseValue))
            {
                return false;
            }

            return null;
        }
    }

    internal class VisibilityToEnabledConverter : IValueConverter
    {
        // Return false if Visibility.Visible, otherwise return true.
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Visibility visibility && targetType == typeof(bool))
            {
                return visibility != Visibility.Visible;
            }
            return DependencyProperty.UnsetValue; // Indicate conversion failure
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    internal class NotificationTypeToIconConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is NotificationType type)
            {
                switch (type)
                {
                    case NotificationType.LogFile:
                        return Application.Current.FindResource("icon.notepad");
                    case NotificationType.Command:
                        return Application.Current.FindResource("icon.app");
                    case NotificationType.Email:
                        return Application.Current.FindResource("icon.email");
                    case NotificationType.Webhook:
                        return Application.Current.FindResource("icon.chat");
                    case NotificationType.Syslog:
                        return Application.Current.FindResource("icon.server");
                    default:
                        return null;
                }
            }

            return null;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    // Shortens a list of strings for display, such as an ignore rule's sources.
    // A list longer than MaxItems keeps its first (MaxItems - 1) items, leaving room
    // for a "+N more" line, so the list never takes more than MaxItems lines.
    // With ConverterParameter=more, returns that "+N more" text instead, or an empty string.
    // A list that's just the "any" keyword shows AnyText instead, if it's set,
    // or nothing at all if HideAny is true.
    // As a MultiBinding of an ignore rule's services and then its destinations, "any" services
    // show AnyTextWithDestinations when the rule has destination addresses, since those are
    // listed above the services.
    internal sealed class ListPreviewConverter : IValueConverter, IMultiValueConverter
    {
        public int MaxItems { get; set; } = 6;

        // Such as "Any IP address".
        public string AnyText { get; set; }

        // For lists that are "any" in most rules, such as destination addresses.
        public bool HideAny { get; set; }

        // Such as "Any port", under a rule's destination addresses.
        public string AnyTextWithDestinations { get; set; }

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Preview(value, parameter, AnyText);
        }

        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            List<string> destinations = values.Length > 1 ? values[1] as List<string> : null;
            bool hasDestinations = destinations != null
                && destinations.Count > 0
                && !(destinations.Count == 1 && destinations[0] == "any");
            return Preview(values[0], parameter, hasDestinations ? AnyTextWithDestinations : AnyText);
        }

        private object Preview(object value, object parameter, string anyText)
        {
            List<string> items = value as List<string>;
            bool isMoreText = (parameter as string) == "more";

            bool isAny = items != null && items.Count == 1 && items[0] == "any";
            if (isAny && HideAny)
            {
                return isMoreText ? (object)string.Empty : new List<string>();
            }
            if (isAny && anyText != null)
            {
                return isMoreText ? (object)string.Empty : new List<string> { anyText };
            }

            if (items == null || items.Count <= MaxItems)
            {
                return isMoreText ? string.Empty : value;
            }

            int shown = MaxItems - 1;
            return isMoreText
                ? (object)$"+{items.Count - shown} more"
                : items.Take(shown).ToList();
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }

    // Shortens a long IPv6 address to its first two groups and its last group, with "…" in place of the rest,
    // such as fe80::da89…c2bb or 2001:db8…f012. The start shows the type of address or its network, and the end
    // tells hosts apart. Addresses up to MaxLength characters are shown in full, which includes every IPv4 address.
    // With ConverterParameter=ToolTip, it returns the full address when it would be shortened, or null for no tooltip.
    internal sealed class ShortAddressConverter : IValueConverter
    {
        // The length of the longest IPv4 address, so IPv6 addresses take no more room than IPv4 addresses.
        private const int MaxLength = 15;

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string address = value?.ToString();
            string shortened = Shorten(address);

            if (parameter as string == "ToolTip")
            {
                return shortened == address ? null : address;
            }
            return shortened;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }

        // Returns the shortened address, or the address unchanged if it's short enough or isn't a plain IPv6 address.
        // An IPv6 address with an IPv4 part, such as ::ffff:192.168.0.1, isn't shortened.
        private static string Shorten(string address)
        {
            if (address == null
                || address.Length <= MaxLength
                || address.IndexOf(':') < 0
                || address.IndexOf('.') >= 0)
            {
                return address;
            }

            // The end of the second group, and the start of the last group.
            int startEnd = IndexAfterSecondGroup(address);
            int endStart = address.LastIndexOf(':') + 1;
            if (startEnd < 0 || endStart >= address.Length || endStart <= startEnd)
            {
                return address;
            }

            string shortened = address.Substring(0, startEnd) + "\u2026" + address.Substring(endStart);
            return shortened.Length < address.Length ? shortened : address;
        }

        // Returns the index just after the second group of hex digits, or -1 if there isn't one.
        // Empty groups, such as the one in fe80::, aren't counted.
        private static int IndexAfterSecondGroup(string address)
        {
            int groups = 0;
            for (int i = 0; i < address.Length; i++)
            {
                // A group starts at a digit that's first in the address or follows a colon.
                if (address[i] != ':' && (i == 0 || address[i - 1] == ':'))
                {
                    groups++;
                }

                // The second group ends at the next colon or the end of the address.
                bool isGroupEnd = address[i] != ':' && (i + 1 == address.Length || address[i + 1] == ':');
                if (groups == 2 && isGroupEnd)
                {
                    return i + 1;
                }
            }
            return -1;
        }
    }

    // Returns true if a scroll viewer has more content below what's shown. Takes its VerticalOffset and
    // ScrollableHeight.
    internal sealed class MoreBelowConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        {
            if (values.Length == 2 && values[0] is double offset && values[1] is double scrollableHeight)
            {
                // Allow a pixel for rounding, so the bottom counts as the bottom.
                return scrollableHeight - offset > 1;
            }
            return false;
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
