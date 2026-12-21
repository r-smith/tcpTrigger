using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Models
{
    public class IgnoreRule : INotifyPropertyChanged
    {
        public DateTime Created { get; set; }
        public DateTime Modified { get; set; }

        private bool _isEnabled;
        public bool IsEnabled
        {
            get { return _isEnabled; }
            set
            {
                _isEnabled = value;
                OnPropertyChanged();
            }
        }
        private string _name;
        public string Name
        {
            get { return _name; }
            set
            {
                _name = value;
                OnPropertyChanged();
            }
        }

        // When the service stops using the rule, in local time, on the hour. Null if the rule never expires.
        private DateTime? _expires;
        public DateTime? Expires
        {
            get { return _expires; }
            set
            {
                _expires = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ExpiresBadgeText));
                OnPropertyChanged(nameof(ExpiredBadgeText));
            }
        }

        // True once the rule's expiry has passed. The service doesn't use an expired rule.
        public bool IsExpired => Expires.HasValue && Expires.Value <= DateTime.Now;

        // The rules list's badges, such as "Expires 2026-12-31" or "Expired". Null hides the badge. They're worked out
        // when the list shows the rule, so a rule that expires while Settings is open still shows its Expires badge
        // until the list shows it again.
        public string ExpiresBadgeText => Expires.HasValue && !IsExpired
            ? "Expires " + Expires.Value.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture)
            : null;
        public string ExpiredBadgeText => IsExpired ? "Expired" : null;

        // The days and hours the rule is active, as written in the configuration: a list of day names, such as
        // "monday,tuesday,wednesday,thursday,friday", and a range of whole hours, such as "09:00-17:00". Both are null
        // if the rule has no schedule, so it's always active. Kept as text, so a schedule the GUI can't read is
        // saved back unchanged.
        private string _scheduleDays;
        public string ScheduleDays
        {
            get { return _scheduleDays; }
            set
            {
                _scheduleDays = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ScheduleBadgeText));
                OnPropertyChanged(nameof(ScheduleErrorBadgeText));
            }
        }
        private string _scheduleHours;
        public string ScheduleHours
        {
            get { return _scheduleHours; }
            set
            {
                _scheduleHours = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ScheduleBadgeText));
                OnPropertyChanged(nameof(ScheduleErrorBadgeText));
            }
        }

        // The rules list's schedule badges, such as "Mon to Fri, 9:00 AM to 5:00 PM", or "Schedule not valid" for a
        // schedule that can't be read. Null hides the badge.
        public string ScheduleBadgeText => ScheduleInput.BadgeText(ScheduleDays, ScheduleHours);
        public string ScheduleErrorBadgeText => ScheduleInput.IsUnreadable(ScheduleDays, ScheduleHours)
            ? "Schedule not valid"
            : null;

        // Why the rule exists, who made it, and how to tell whether it's still needed. Can be several lines.
        // Empty if the rule has no notes.
        private string _notes = "";
        public string Notes
        {
            get { return _notes; }
            set
            {
                _notes = value;
                OnPropertyChanged();
            }
        }

        // True for a rule added by importing, until settings are saved. It isn't saved to the configuration.
        private bool _isImported;
        public bool IsImported
        {
            get { return _isImported; }
            set
            {
                _isImported = value;
                OnPropertyChanged();
            }
        }

        // Source IP addresses, such as 192.168.0.1, 192.168.0.1-192.168.1.50, 192.168.0.1-100, 192.168.0.0/24,
        // fe80::1, or fd00::/8.
        // Or just "any", which matches both IPv4 and IPv6.
        private List<string> _sources;
        public List<string> Sources
        {
            get { return _sources; }
            set
            {
                _sources = value;
                OnPropertyChanged();
            }
        }
        // Destination IP addresses (this computer's own), in the same forms as Sources. Or just "any".
        private List<string> _destinations = new List<string> { "any" };
        public List<string> Destinations
        {
            get { return _destinations; }
            set
            {
                _destinations = value;
                OnPropertyChanged();
            }
        }

        // Ports and protocols, such as "443", "tcp:8000-9000", "udp:53", "icmp", or "namepoisoning". Or just "any".
        private List<string> _services;
        public List<string> Services
        {
            get { return _services; }
            set
            {
                _services = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }
}
