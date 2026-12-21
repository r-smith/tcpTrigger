using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace tcpTrigger
{
    // An enabled ignore rule from the configuration. Packets and name poisoning detections that match it don't trigger
    // notifications. A packet matches if its source, destination, and service are all in the rule's lists.
    internal class IgnoreRule
    {
        private const string Any = "any";

        // Day names for schedules, in DayOfWeek order (Sunday is 0).
        private static readonly string[] s_dayNames =
        {
            "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"
        };

        public string Name { get; }

        // Source IP addresses, such as 192.168.0.1, 192.168.0.1-192.168.1.50, 192.168.0.1-100, 192.168.0.0/24,
        // fe80::1, or fd00::/8.
        // Or just "any", which matches both IPv4 and IPv6.
        public List<string> Sources { get; }

        // Destination IP addresses (this computer's own), in the same forms as Sources. Or just "any".
        public List<string> Destinations { get; }

        // Ports and protocols, such as "443", "tcp:8000-9000", "udp:53", "icmp", or "namepoisoning". Or just "any".
        public List<string> Services { get; }

        // When the service stops using the rule, in UTC. Null if the rule never expires.
        public DateTime? ExpiresUtc { get; }

        // True if the rule has an expiry that can't be read. The rule isn't used.
        public bool IsExpiryInvalid { get; }

        // The schedule's days and hours as written in the configuration, such as "monday,tuesday" and
        // "09:00-17:00". Both are null if the rule has no schedule, so it's always active.
        public string ScheduleDays { get; }
        public string ScheduleHours { get; }

        // True if the rule has a schedule that can't be read. The rule isn't used.
        public bool IsScheduleInvalid { get; }

        // Entries that aren't valid. They're skipped.
        public List<string> InvalidEntries { get; } = new List<string>();

        // False if the rule can't be used because its source or service list is empty,
        // or a list has no valid entries.
        public bool IsUsable => _sourceRanges.Count + _sourcePrefixes.Count > 0
            && _destinationRanges.Count + _destinationPrefixes.Count > 0
            && _serviceRanges.Count > 0;

        // Sources, Destinations, and Services, parsed when the rule is created.
        // IPv4 addresses become number ranges, and IPv6 addresses become prefixes.
        private readonly List<AddressRange> _sourceRanges = new List<AddressRange>();
        private readonly List<IPv6Prefix> _sourcePrefixes = new List<IPv6Prefix>();
        private readonly List<AddressRange> _destinationRanges = new List<AddressRange>();
        private readonly List<IPv6Prefix> _destinationPrefixes = new List<IPv6Prefix>();
        private readonly List<ServiceRange> _serviceRanges;

        // The hours the rule is active, in local time: one mask per day of the week, indexed by DayOfWeek. Bit 0 is
        // midnight to 1 AM, and bit 23 is 11 PM to midnight. Null if the rule has no schedule.
        private readonly int[] _activeHours;

        public IgnoreRule(string name, List<string> sources, List<string> destinations, List<string> services,
            string expires = null, string scheduleDays = null, string scheduleHours = null)
        {
            Name = name;
            Sources = sources;
            Destinations = destinations.Count == 0 ? new List<string> { Any } : destinations;
            Services = services;

            ParseAddresses(Sources, _sourceRanges, _sourcePrefixes);
            ParseAddresses(Destinations, _destinationRanges, _destinationPrefixes);
            _serviceRanges = ParseServices(Services);

            // The expiry is written in UTC, such as 2026-12-31T17:00:00Z.
            if (!string.IsNullOrWhiteSpace(expires))
            {
                if (DateTime.TryParse(
                    expires, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTime expiresUtc))
                {
                    ExpiresUtc = expiresUtc;
                }
                else
                {
                    IsExpiryInvalid = true;
                }
            }

            if (scheduleDays != null || scheduleHours != null)
            {
                ScheduleDays = scheduleDays;
                ScheduleHours = scheduleHours;
                _activeHours = ParseSchedule(scheduleDays, scheduleHours);
                IsScheduleInvalid = _activeHours == null;
            }
        }

        // Returns true if the rule has an expiry and `nowUtc` is at or past it.
        public bool IsExpired(DateTime nowUtc)
        {
            return ExpiresUtc.HasValue && nowUtc >= ExpiresUtc.Value;
        }

        // Returns true if the packet matches this rule.
        public bool Matches(PacketHeader header)
        {
            bool isAddressMatch = header.IsIPv6
                ? ContainsAddress(_sourcePrefixes, header.SourceIP) && ContainsAddress(_destinationPrefixes, header.DestinationIP)
                : ContainsAddress(_sourceRanges, header.SourceAddress) && ContainsAddress(_destinationRanges, header.DestinationAddress);

            if (!isAddressMatch)
            {
                return false;
            }

            // Name poisoning detections only match "namepoisoning" and "any", not UDP ports.
            bool isServiceMatch = header.MatchType == PacketMatch.NamePoisoning
                ? _serviceRanges.Exists(service => service.IsNamePoisoning)
                : MatchesService(header.ProtocolType, header.DestinationPort);

            // The clock is only read for a rule with a schedule, and only once everything else matches.
            return isServiceMatch && (_activeHours == null || IsActiveAt(DateTime.Now));
        }

        // Returns true if the local time `now` falls in the rule's active hours.
        private bool IsActiveAt(DateTime now)
        {
            return (_activeHours[(int)now.DayOfWeek] & (1 << now.Hour)) != 0;
        }

        // Returns true if any of the ranges contains the address.
        private static bool ContainsAddress(List<AddressRange> ranges, uint address)
        {
            foreach (AddressRange range in ranges)
            {
                if (range.Contains(address))
                {
                    return true;
                }
            }
            return false;
        }

        // Returns true if any of the prefixes contains the IPv6 address.
        private static bool ContainsAddress(List<IPv6Prefix> prefixes, IPAddress address)
        {
            byte[] bytes = address.GetAddressBytes();
            foreach (IPv6Prefix prefix in prefixes)
            {
                if (prefix.Contains(bytes))
                {
                    return true;
                }
            }
            return false;
        }

        // Returns true if any of the rule's services matches the protocol and port.
        private bool MatchesService(Protocol protocol, ushort port)
        {
            foreach (ServiceRange service in _serviceRanges)
            {
                if (service.Matches(protocol, port))
                {
                    return true;
                }
            }
            return false;
        }

        // Adds each IPv4 entry to ranges and each IPv6 entry to prefixes. "any" is added to both.
        private void ParseAddresses(List<string> entries, List<AddressRange> ranges, List<IPv6Prefix> prefixes)
        {
            foreach (string entry in entries)
            {
                string text = entry.Trim().ToLowerInvariant();
                if (text == Any)
                {
                    ranges.Add(new AddressRange(uint.MinValue, uint.MaxValue));
                    prefixes.Add(new IPv6Prefix(new byte[16], 0));
                    continue;
                }

                // Only IPv6 addresses contain a colon.
                if (text.Contains(':'))
                {
                    IPv6Prefix prefix = ParseIPv6(text);
                    if (prefix == null)
                    {
                        InvalidEntries.Add(entry);
                    }
                    else
                    {
                        prefixes.Add(prefix);
                    }
                    continue;
                }

                AddressRange range = ParseAddress(text);
                if (range == null)
                {
                    InvalidEntries.Add(entry);
                }
                else
                {
                    ranges.Add(range);
                }
            }
        }

        // Builds the active hours from a comma-separated list of day names and a range such as "09:00-17:00".
        // A range whose end is earlier than its start runs overnight, into the next day. Returns null if the days
        // or hours aren't valid.
        private static int[] ParseSchedule(string days, string hours)
        {
            if (days == null || !TryParseHours(hours, out int start, out int end))
            {
                return null;
            }

            // An overnight range, such as 22:00-02:00, is 4 hours.
            int hourCount = end > start ? end - start : end + 24 - start;

            int[] activeHours = new int[7];
            bool hasDay = false;
            foreach (string entry in days.Split(','))
            {
                string name = entry.Trim().ToLowerInvariant();
                if (name.Length == 0)
                {
                    continue;
                }

                int day = Array.IndexOf(s_dayNames, name);
                if (day < 0)
                {
                    return null;
                }

                hasDay = true;
                for (int i = 0; i < hourCount; i++)
                {
                    int hour = start + i;
                    activeHours[(day + hour / 24) % 7] |= 1 << (hour % 24);
                }
            }
            return hasDay ? activeHours : null;
        }

        // Parses a range of whole hours in 24-hour time, such as "09:00-17:00". The start is 00:00 to 23:00. An end of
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

        // Parses a whole hour such as "9:00" or "09:00", from 00:00 to 24:00.
        private static bool TryParseHour(string text, out int hour)
        {
            hour = 0;
            string[] parts = text.Trim().Split(':');
            return parts.Length == 2
                && parts[1] == "00"
                && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out hour)
                && hour <= 24;
        }

        private List<ServiceRange> ParseServices(List<string> entries)
        {
            List<ServiceRange> services = new List<ServiceRange>();
            foreach (string entry in entries)
            {
                ServiceRange service = ParseService(entry.Trim().ToLowerInvariant());
                if (service == null)
                {
                    InvalidEntries.Add(entry);
                }
                else
                {
                    services.Add(service);
                }
            }
            return services;
        }

        // Parses a single IPv4 address (192.168.0.1), a range (192.168.0.1-192.168.1.50 or 192.168.0.1-100),
        // or CIDR notation (192.168.0.0/24). Returns null if the entry isn't valid.
        private static AddressRange ParseAddress(string entry)
        {
            // A range: the end is a full address, or just the last octet of the end address.
            if (entry.Contains('-'))
            {
                string[] rangeParts = entry.Split('-');
                if (rangeParts.Length != 2 || !TryParseIPv4(rangeParts[0], out uint start))
                {
                    return null;
                }

                uint end;
                if (rangeParts[1].Contains('.'))
                {
                    if (!TryParseIPv4(rangeParts[1], out end))
                    {
                        return null;
                    }
                }
                else if (byte.TryParse(rangeParts[1], out byte endOctet))
                {
                    end = (start & 0xFFFFFF00) | endOctet;
                }
                else
                {
                    return null;
                }

                if (end <= start)
                {
                    return null;
                }
                return new AddressRange(start, end);
            }

            // A single address, or CIDR notation.
            string[] parts = entry.Split('/');
            if (parts.Length > 2 || !TryParseIPv4(parts[0], out uint ip))
            {
                return null;
            }
            if (parts.Length == 1)
            {
                return new AddressRange(ip, ip);
            }
            if (!int.TryParse(parts[1], out int prefix) || prefix < 0 || prefix > 32)
            {
                return null;
            }

            // A /0 would shift by 32, which C# treats as a shift by 0. Handle it separately.
            uint mask = prefix == 0 ? 0 : uint.MaxValue << (32 - prefix);
            return new AddressRange(ip & mask, (ip & mask) | ~mask);
        }

        // Parses a single IPv6 address (fe80::1) or CIDR notation (fd00::/8). Ranges aren't supported for IPv6.
        // A zone ID, such as the %11 in fe80::1%11, is accepted and ignored. Returns null if the entry isn't valid.
        private static IPv6Prefix ParseIPv6(string entry)
        {
            string[] parts = entry.Split('/');
            if (parts.Length > 2
                || !IPAddress.TryParse(parts[0], out IPAddress address)
                || address.AddressFamily != AddressFamily.InterNetworkV6)
            {
                return null;
            }
            if (parts.Length == 1)
            {
                return new IPv6Prefix(address.GetAddressBytes(), 128);
            }
            if (!int.TryParse(parts[1], out int length) || length < 0 || length > 128)
            {
                return null;
            }
            return new IPv6Prefix(address.GetAddressBytes(), length);
        }

        // Parses "any", a protocol (tcp, udp, icmp), "namepoisoning", a port (443), a port range (8000-9000),
        // or either of those with "tcp:" or "udp:" in front. A port without a protocol is a TCP port.
        // Returns null if the entry isn't valid.
        private static ServiceRange ParseService(string entry)
        {
            switch (entry)
            {
                case Any:
                    return new ServiceRange(isTcp: true, isUdp: true, isIcmp: true, ushort.MinValue, ushort.MaxValue, isNamePoisoning: true);
                case "tcp":
                    return new ServiceRange(isTcp: true, isUdp: false, isIcmp: false, ushort.MinValue, ushort.MaxValue);
                case "udp":
                    return new ServiceRange(isTcp: false, isUdp: true, isIcmp: false, ushort.MinValue, ushort.MaxValue);
                case "icmp":
                    return new ServiceRange(isTcp: false, isUdp: false, isIcmp: true, ushort.MinValue, ushort.MaxValue);
                case "namepoisoning":
                    return new ServiceRange(isTcp: false, isUdp: false, isIcmp: false, ushort.MinValue, ushort.MaxValue, isNamePoisoning: true);
            }

            bool isUdp = false;
            string ports = entry;
            if (entry.StartsWith("tcp:", StringComparison.Ordinal))
            {
                ports = entry.Substring("tcp:".Length);
            }
            else if (entry.StartsWith("udp:", StringComparison.Ordinal))
            {
                isUdp = true;
                ports = entry.Substring("udp:".Length);
            }

            string[] range = ports.Split('-');
            if (range.Length > 2
                || !TryParsePort(range[0], out ushort start)
                || !TryParsePort(range[range.Length - 1], out ushort end)
                || start > end)
            {
                return null;
            }
            return new ServiceRange(isTcp: !isUdp, isUdp, isIcmp: false, start, end);
        }

        // Converts an IPv4 address to a number. Returns false if it isn't valid.
        private static bool TryParseIPv4(string text, out uint ip)
        {
            ip = 0;
            string[] octets = text.Split('.');
            if (octets.Length != 4)
            {
                return false;
            }

            foreach (string octet in octets)
            {
                if (!byte.TryParse(octet, out byte value))
                {
                    return false;
                }
                ip = (ip << 8) | value;
            }
            return true;
        }

        private static bool TryParsePort(string text, out ushort port)
        {
            return ushort.TryParse(text, out port) && port > 0;
        }

        // A range of IPv4 addresses, stored as numbers.
        private class AddressRange
        {
            public uint Start { get; }
            public uint End { get; }

            public AddressRange(uint start, uint end)
            {
                Start = start;
                End = end;
            }

            public bool Contains(uint ip)
            {
                return ip >= Start && ip <= End;
            }
        }

        // An IPv6 address and prefix length, such as fd00::/8. A single address has a length of 128.
        private class IPv6Prefix
        {
            // The address's 16 bytes, with the bits after the prefix cleared.
            private readonly byte[] _address;
            private readonly int _length;

            public IPv6Prefix(byte[] address, int length)
            {
                _address = address;
                _length = length;

                // Clear the bits after the prefix, so only the prefix is compared.
                for (int bit = length; bit < 128; bit++)
                {
                    _address[bit / 8] &= (byte)~(0x80 >> (bit % 8));
                }
            }

            // Returns true if the first _length bits of the address match the prefix.
            public bool Contains(byte[] address)
            {
                int fullBytes = _length / 8;
                for (int i = 0; i < fullBytes; i++)
                {
                    if (address[i] != _address[i])
                    {
                        return false;
                    }
                }

                // Compare the bits left over in a partial byte, such as the first 2 bits of byte 1 for a /10.
                int remainingBits = _length % 8;
                if (remainingBits == 0)
                {
                    return true;
                }
                byte mask = (byte)(0xFF << (8 - remainingBits));
                return (address[fullBytes] & mask) == _address[fullBytes];
            }
        }

        // The protocols a service entry applies to, and its ports for TCP and UDP.
        private class ServiceRange
        {
            public bool IsTcp { get; }
            public bool IsUdp { get; }
            public bool IsIcmp { get; }
            public bool IsNamePoisoning { get; }
            public ushort StartPort { get; }
            public ushort EndPort { get; }

            public ServiceRange(bool isTcp, bool isUdp, bool isIcmp, ushort startPort, ushort endPort, bool isNamePoisoning = false)
            {
                IsTcp = isTcp;
                IsUdp = isUdp;
                IsIcmp = isIcmp;
                IsNamePoisoning = isNamePoisoning;
                StartPort = startPort;
                EndPort = endPort;
            }

            // ICMP has no ports, so only the protocol is checked.
            public bool Matches(Protocol protocol, ushort port)
            {
                switch (protocol)
                {
                    case Protocol.Icmp:
                        return IsIcmp;
                    case Protocol.Tcp:
                        return IsTcp && port >= StartPort && port <= EndPort;
                    case Protocol.Udp:
                        return IsUdp && port >= StartPort && port <= EndPort;
                    default:
                        return false;
                }
            }
        }
    }
}
