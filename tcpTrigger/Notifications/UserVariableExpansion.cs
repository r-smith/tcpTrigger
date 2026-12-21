using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace tcpTrigger
{
    // Replaces {VARIABLE} placeholders in user-configured text with details of a detection.
    internal static class UserVariableExpansion
    {
        // The variable names. In a template, it's written in braces, like {SOURCE_IP}.
        private const string SensorName = "SENSOR_NAME";
        private const string SourceIp = "SOURCE_IP";
        private const string SourcePort = "SOURCE_PORT";
        private const string SourceHostname = "SOURCE_HOSTNAME";
        private const string SourceOsGuess = "SOURCE_OS_GUESS";
        private const string DestinationIp = "DESTINATION_IP";
        private const string DestinationPort = "DESTINATION_PORT";
        private const string DestinationHostname = "DESTINATION_HOSTNAME";
        private const string DestinationMac = "DESTINATION_MAC";
        private const string Timestamp = "TIMESTAMP";
        private const string DetectionType = "DETECTION_TYPE";
        private const string Protocol = "PROTOCOL";
        private const string TcpFlags = "TCP_FLAGS";
        private const string IcmpType = "ICMP_TYPE";
        private const string Ttl = "TTL";
        private const string DetectionLog = "DETECTION_LOG";
        private const string DetectionCount = "DETECTION_COUNT";
        private const string DestinationServices = "DESTINATION_SERVICES";
        private const string LookupName = "LOOKUP_NAME";
        private const string AnsweredAddress = "ANSWERED_ADDRESS";

        // The {DETECTION_TYPE} values.
        private const string ConnectionDetectionType = "Connection";
        private const string NamePoisoningDetectionType = "Name poisoning";

        // More services than this are given as a count for each protocol, such as "1,000 TCP ports".
        private const int MaxListedServices = 15;

        // A message that covers several sources lists this many in {SOURCE_IP}, then counts the rest.
        private const int MaxListedSources = 3;

        // The most addresses in {ANSWERED_ADDRESS}. Usually there's only one. The event log lists them all.
        private const int MaxListedAnsweredAddresses = 10;

        // {SOURCE_HOSTNAME} in a message that covers several sources. Their hostnames aren't looked up, since
        // that could take a long time.
        private const string MultipleSources = "Multiple sources";

        // A valid hostname: labels of letters, numbers, hyphens, and underscores, separated by dots. Each label
        // is 1 to 63 characters and doesn't start or end with a hyphen. \z rather than $, so a trailing line
        // break doesn't match.
        private static readonly Regex s_hostnamePattern = new Regex(
            @"^[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?(\.[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?)*\z");

        // How long a command's hostname lookup is reused. Commands run on the detection queue thread, so a slow
        // lookup holds up every notification behind it. Reusing it means a scan from one source costs one lookup,
        // not one for every detection.
        private static readonly TimeSpan s_hostnameCacheTime = TimeSpan.FromMinutes(10);

        // The most hostnames kept. The cache is emptied when it's full.
        private const int MaxCachedHostnames = 1000;

        // Commands' hostname lookups, by address: the hostname (empty if it has none) and when it was looked up.
        // Only used on the detection queue thread.
        private static readonly Dictionary<IPAddress, (string Hostname, DateTime LookedUp)> s_hostnameCache =
            new Dictionary<IPAddress, (string Hostname, DateTime LookedUp)>();

        // Replaces the variables for a command: the details of one detection.
        public static string GetExpandedString(string message, PacketHeader header)
        {
            // Hostnames are only looked up if they're used, since a lookup can be slow.
            Lazy<string> sourceHostname = new Lazy<string>(() => GetCachedHostname(header.SourceIP));
            Lazy<string> destinationHostname = new Lazy<string>(() => GetCachedHostname(header.DestinationIP));
            return TemplateEngine.Expand(message, name => GetCommandValue(name, header, sourceHostname, destinationHostname));
        }

        // Replaces the variables for a batch of detections, such as an email. Each batch is for one source IP.
        // If that source IP hit more than one interface, {DESTINATION_IP} and {DESTINATION_MAC} list each, separated by commas.
        // sourceIp is null for a message that covers several sources, which lists them in the source variables.
        // If escapeJson is true, each variable's value is escaped so it's safe inside a JSON string.
        public static string GetExpandedString(string message, IPAddress sourceIp, DetectionSummary summary, bool escapeJson = false)
        {
            Lazy<string> sourceHostname = new Lazy<string>(() => GetHostname(sourceIp));
            return TemplateEngine.Expand(message, name => Escape(GetBatchValue(name, sourceIp, summary, sourceHostname), escapeJson));
        }

        // Returns a variable's value for a command, or null if it isn't a command variable.
        private static string GetCommandValue(string name, PacketHeader header, Lazy<string> sourceHostname, Lazy<string> destinationHostname)
        {
            bool isNamePoisoning = header.MatchType == PacketMatch.NamePoisoning;
            switch (name)
            {
                case SensorName:
                    return Environment.MachineName;
                case SourceIp:
                    return header.SourceIP?.ToString() ?? string.Empty;
                case SourcePort:
                    return isNamePoisoning ? string.Empty : header.SourcePort.ToString();
                case SourceHostname:
                    return sourceHostname.Value;
                case SourceOsGuess:
                    return GetSourceOsGuess(header);
                case DestinationIp:
                    return header.DestinationIP?.ToString() ?? string.Empty;
                case DestinationPort:
                    return isNamePoisoning ? string.Empty : header.DestinationPort.ToString();
                case DestinationHostname:
                    return destinationHostname.Value;
                case DestinationMac:
                    return header.DestinationMacAsString ?? string.Empty;
                case Timestamp:
                    return header.Timestamp.ToString(Settings.TimestampFormat);
                case DetectionType:
                    return GetDetectionType(header);
                case Protocol:
                    return isNamePoisoning ? string.Join(",", header.NamePoisoningProtocolNames) : header.MatchTypeName ?? string.Empty;
                case TcpFlags:
                    return header.TcpFlagNames ?? string.Empty;
                case IcmpType:
                    return header.MatchType == PacketMatch.IcmpRequest ? header.IcmpTypeName ?? string.Empty : string.Empty;
                case Ttl:
                    return GetTtl(header)?.ToString() ?? string.Empty;
                case LookupName:
                    return header.NamePoisoningLookupName ?? string.Empty;
                case AnsweredAddress:
                    return string.Join(",", GetAnsweredAddresses(header).Take(MaxListedAnsweredAddresses));
                default:
                    return null;
            }
        }

        // Returns a variable's value for a batch, or null if it isn't a batch variable.
        private static string GetBatchValue(string name, IPAddress sourceIp, DetectionSummary summary, Lazy<string> sourceHostname)
        {
            switch (name)
            {
                case SensorName:
                    return Environment.MachineName;
                case SourceIp:
                    return sourceIp?.ToString() ?? GetSourceList(summary.SourceIps);
                case SourceHostname:
                    return sourceIp == null ? MultipleSources : sourceHostname.Value;
                case SourceOsGuess:
                    return string.Join(", ", summary.SourceOsGuesses);
                case DestinationIp:
                    return string.Join(", ", summary.DestinationIps);
                case DestinationMac:
                    return string.Join(", ", summary.DestinationMacs);
                case DestinationServices:
                    return GetDestinationServices(summary);
                case DetectionCount:
                    return summary.Count.ToString();
                case DetectionType:
                    // A batch only has one kind of detection, so the first detection gives the type.
                    return GetDetectionType(summary.Detections[0]);
                case LookupName:
                    return string.Join(", ", summary.LookupNames);
                case AnsweredAddress:
                    return GetAnsweredAddressList(summary.AnsweredAddresses);
                case DetectionLog:
                    return GetDetectionLog(summary, includeSource: sourceIp == null);
                default:
                    return null;
            }
        }

        // Escapes the text so it's safe inside a JSON string, if escapeJson is true.
        private static string Escape(string text, bool escapeJson)
        {
            if (!escapeJson || text == null)
            {
                return text;
            }

            // Serialize returns the text as a quoted JSON string. The quotes are removed, since the body has its own.
            string quoted = new JavaScriptSerializer().Serialize(text);
            return quoted.Substring(1, quoted.Length - 2);
        }

        // Returns a line for each kept detection, then a line counting any more, such as "...and 2,400 more detections".
        // includeSource starts each line with its source IP, for a message that covers several sources.
        private static string GetDetectionLog(DetectionSummary summary, bool includeSource)
        {
            string log = string.Join(
                Environment.NewLine,
                summary.Detections.Select(detection => GetDetectionLogLine(detection, includeSource)));
            int more = summary.Count - summary.Detections.Count;
            if (more > 0)
            {
                log += Environment.NewLine + (more == 1 ? "...and 1 more detection" : $"...and {more:N0} more detections");
            }
            return log;
        }

        // Returns the sources, such as "10.0.0.5, 10.0.0.6, 10.0.0.7 and 20 more".
        private static string GetSourceList(List<IPAddress> sourceIps)
        {
            List<string> sources = sourceIps.ConvertAll(ip => ip.ToString());
            if (sources.Count <= MaxListedSources)
            {
                return JoinWithAnd(sources);
            }
            int more = sources.Count - MaxListedSources;
            return string.Join(", ", sources.Take(MaxListedSources)) + $" and {more:N0} more";
        }

        // Returns a one-line description of a detection, for {DETECTION_LOG}. includeSource starts the line's
        // description with the source IP, such as "10.0.0.6 tried connecting to TCP port 445 on 192.0.2.10".
        private static string GetDetectionLogLine(PacketHeader packetHeader, bool includeSource)
        {
            string logText;
            switch (packetHeader.MatchType)
            {
                case PacketMatch.TcpConnect:
                    logText = $"Tried connecting to TCP port {packetHeader.DestinationPort} on {packetHeader.DestinationIP}";
                    break;
                case PacketMatch.UdpCommunication:
                    logText = $"Sent a UDP packet to port {packetHeader.DestinationPort} on {packetHeader.DestinationIP}";
                    break;
                case PacketMatch.IcmpRequest:
                    logText = $"Sent an ICMP {packetHeader.IcmpTypeName} request to {packetHeader.DestinationIP}";
                    break;
                case PacketMatch.NamePoisoning:
                    logText = $"Answered a lookup for {packetHeader.NamePoisoningLookupName} over "
                        + $"{JoinWithAnd(packetHeader.NamePoisoningProtocolNames)}, on {packetHeader.DestinationIP}";
                    break;
                default:
                    logText = string.Empty;
                    break;
            }
            if (includeSource && logText.Length > 0)
            {
                logText = $"{packetHeader.SourceIP} {char.ToLowerInvariant(logText[0])}{logText.Substring(1)}";
            }
            return $"{packetHeader.Timestamp.ToString(Settings.TimestampFormat)}  {logText}";
        }

        // Returns the services in the detections, each listed once, in ignore rule syntax:
        // TCP ports lowest first, then UDP ports, then icmp. For example, "tcp:22, tcp:443, udp:53, icmp".
        // If there are more than MaxListedServices, the ports are counted instead, such as "1,000 TCP ports, icmp".
        private static string GetDestinationServices(DetectionSummary summary)
        {
            List<ushort> tcpPorts = summary.TcpPorts.OrderBy(port => port).ToList();
            List<ushort> udpPorts = summary.UdpPorts.OrderBy(port => port).ToList();
            bool hasIcmp = summary.HasIcmp;

            List<string> services = new List<string>();
            if (tcpPorts.Count + udpPorts.Count + (hasIcmp ? 1 : 0) <= MaxListedServices)
            {
                services.AddRange(tcpPorts.Select(port => $"tcp:{port}"));
                services.AddRange(udpPorts.Select(port => $"udp:{port}"));
            }
            else
            {
                if (tcpPorts.Count > 0)
                {
                    services.Add(GetPortCount(tcpPorts.Count, "TCP"));
                }
                if (udpPorts.Count > 0)
                {
                    services.Add(GetPortCount(udpPorts.Count, "UDP"));
                }
            }
            if (hasIcmp)
            {
                services.Add("icmp");
            }

            return string.Join(", ", services);
        }

        // Returns a count of ports, such as "1 UDP port" or "1,000 TCP ports".
        private static string GetPortCount(int count, string protocol)
        {
            return count == 1 ? $"1 {protocol} port" : $"{count:N0} {protocol} ports";
        }

        // Joins the items into a list like "A, B and C".
        private static string JoinWithAnd(List<string> items)
        {
            if (items.Count == 1)
            {
                return items[0];
            }
            return string.Join(", ", items.Take(items.Count - 1)) + " and " + items[items.Count - 1];
        }

        // The addresses the name poisoning detection's answers gave, each listed once. Empty for other detections.
        private static IEnumerable<IPAddress> GetAnsweredAddresses(PacketHeader header)
        {
            return header.NamePoisoningAnswers == null
                ? Enumerable.Empty<IPAddress>()
                : header.NamePoisoningAnswers.SelectMany(answer => answer.Addresses).Distinct();
        }

        // Returns the addresses, such as "10.0.0.5, 10.0.0.6". Any past MaxListedAnsweredAddresses are counted instead,
        // such as "... and 20 more".
        private static string GetAnsweredAddressList(List<IPAddress> addresses)
        {
            string list = string.Join(", ", addresses.Take(MaxListedAnsweredAddresses));
            int more = addresses.Count - MaxListedAnsweredAddresses;
            return more > 0 ? $"{list} and {more:N0} more" : list;
        }

        // The detection's {DETECTION_TYPE}.
        private static string GetDetectionType(PacketHeader header)
        {
            return header.MatchType == PacketMatch.NamePoisoning ? NamePoisoningDetectionType : ConnectionDetectionType;
        }

        // The detection's TTL, or null if it isn't known. IPv6 has no TTL, since the hop limit isn't captured.
        // A name poisoning detection uses the TTL of an answer from its source IP.
        private static byte? GetTtl(PacketHeader header)
        {
            if (header.MatchType == PacketMatch.NamePoisoning)
            {
                return header.NamePoisoningSourceTtl;
            }
            return header.IsIPv6 ? (byte?)null : header.Ttl;
        }

        // Guesses the source's OS from the packet's TTL. Each OS starts packets at a fixed TTL.
        // Returns "Unknown" when the TTL isn't known.
        public static string GetSourceOsGuess(PacketHeader header)
        {
            byte? knownTtl = GetTtl(header);
            if (!knownTtl.HasValue)
            {
                return "Unknown";
            }

            byte ttl = knownTtl.Value;
            if (ttl <= 64)
            {
                return "Linux/macOS/Unix";
            }
            if (ttl <= 128)
            {
                return "Windows";
            }
            return "Network device";
        }

        // Returns the address's hostname for a command, from the cache if it was looked up recently.
        private static string GetCachedHostname(IPAddress address)
        {
            DateTime now = DateTime.UtcNow;
            if (s_hostnameCache.TryGetValue(address, out (string Hostname, DateTime LookedUp) cached)
                && now - cached.LookedUp < s_hostnameCacheTime)
            {
                return cached.Hostname;
            }

            string hostname = GetHostname(address);
            if (s_hostnameCache.Count >= MaxCachedHostnames)
            {
                s_hostnameCache.Clear();
            }
            s_hostnameCache[address] = (hostname, now);
            return hostname;
        }

        // Looks up the address's hostname in DNS. Returns an empty string if the lookup fails or finds no name.
        // Also returns an empty string if the name isn't a valid hostname, since the lookup can return any text.
        private static string GetHostname(IPAddress address)
        {
            try
            {
                string hostname = Dns.GetHostEntry(address).HostName.TrimEnd('.');

                // No name, invalid, or too long.
                if (hostname == address.ToString() || hostname.Length > 253 || !s_hostnamePattern.IsMatch(hostname))
                {
                    return string.Empty;
                }
                return hostname;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
