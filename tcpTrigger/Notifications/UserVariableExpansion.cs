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
        public const string SensorName = "{SENSOR_NAME}";
        public const string SourceIp = "{SOURCE_IP}";
        public const string SourcePort = "{SOURCE_PORT}";
        public const string SourceHostname = "{SOURCE_HOSTNAME}";
        public const string SourceOsGuess = "{SOURCE_OS_GUESS}";
        public const string DestinationIp = "{DESTINATION_IP}";
        public const string DestinationPort = "{DESTINATION_PORT}";
        public const string DestinationHostname = "{DESTINATION_HOSTNAME}";
        public const string DestinationMac = "{DESTINATION_MAC}";
        public const string Timestamp = "{TIMESTAMP}";
        public const string DetectionType = "{DETECTION_TYPE}";
        public const string Protocol = "{PROTOCOL}";
        public const string TcpFlags = "{TCP_FLAGS}";
        public const string IcmpType = "{ICMP_TYPE}";
        public const string Ttl = "{TTL}";
        public const string DetectionLog = "{DETECTION_LOG}";
        public const string DetectionCount = "{DETECTION_COUNT}";
        public const string DestinationServices = "{DESTINATION_SERVICES}";
        public const string LookupName = "{LOOKUP_NAME}";
        public const string AnsweredAddress = "{ANSWERED_ADDRESS}";

        // The {DETECTION_TYPE} values.
        private const string ConnectionDetectionType = "Connection";
        private const string NamePoisonDetectionType = "Name poison";

        // More services than this are given as a count for each protocol, such as "1,000 TCP ports".
        private const int MaxListedServices = 15;

        // A valid hostname: labels of letters, numbers, hyphens, and underscores, separated by dots. Each label
        // is 1 to 63 characters and doesn't start or end with a hyphen. \z rather than $, so a trailing line
        // break doesn't match.
        private static readonly Regex s_hostnamePattern = new Regex(
            @"^[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?(\.[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?)*\z");

        // Names used by version 1.3.5 and earlier. Still replaced so their configurations keep working.
        private const string OldConnectionLog = "{CONNECTION_LOG}";
        private const string OldInterfaceIp = "{INTERFACE_IP}";

        // Replaces the variables for a command: the details of one detection.
        public static string GetExpandedString(string message, PacketHeader header)
        {
            bool isNamePoison = header.MatchType == PacketMatch.NamePoison;
            message = message.Replace(SensorName, Environment.MachineName);
            message = message.Replace(SourceIp, header.SourceIP?.ToString());
            message = message.Replace(SourcePort, isNamePoison ? string.Empty : header.SourcePort.ToString());
            message = message.Replace(DestinationIp, header.DestinationIP?.ToString());
            message = message.Replace(DestinationPort, isNamePoison ? string.Empty : header.DestinationPort.ToString());
            message = message.Replace(DestinationMac, header.DestinationMacAsString);
            message = message.Replace(TcpFlags, header.TcpFlagNames);
            message = message.Replace(IcmpType, header.MatchType == PacketMatch.IcmpRequest ? header.IcmpTypeName : string.Empty);
            message = message.Replace(Ttl, GetTtl(header)?.ToString() ?? string.Empty);
            message = message.Replace(SourceOsGuess, GetSourceOsGuess(header));
            message = message.Replace(Timestamp, header.Timestamp.ToString(Settings.TimestampFormat));
            message = message.Replace(DetectionType, GetDetectionType(header));
            message = message.Replace(LookupName, header.NamePoisonLookupName ?? string.Empty);
            message = message.Replace(AnsweredAddress, string.Join(",", GetAnsweredAddresses(new List<PacketHeader> { header })));
            message = message.Replace(Protocol, isNamePoison ? string.Join(",", header.NamePoisonProtocolNames) : header.MatchTypeName);

            if (message.Contains(SourceHostname))
            {
                message = message.Replace(SourceHostname, GetHostname(header.SourceIP));
            }
            if (message.Contains(DestinationHostname))
            {
                message = message.Replace(DestinationHostname, GetHostname(header.DestinationIP));
            }

            return message;
        }

        // Replaces the variables for a batch of detections, such as an email. Each batch is for one source IP.
        // If that source IP hit more than one interface, {DESTINATION_IP} and {DESTINATION_MAC} list each, separated by commas.
        // If escapeJson is true, each variable's value is escaped so it's safe inside a JSON string.
        public static string GetExpandedString(string message, IPAddress sourceIp, List<PacketHeader> detections, bool escapeJson = false)
        {
            string destinationIps = Escape(string.Join(", ", detections.Select(d => d.DestinationIP.ToString()).Distinct()), escapeJson);
            string destinationMacs = Escape(string.Join(", ", detections.Select(d => d.DestinationMacAsString).Distinct()), escapeJson);
            string detectionLog = Escape(string.Join(Environment.NewLine, detections.Select(GetDetectionLogLine)), escapeJson);

            message = message.Replace(SensorName, Escape(Environment.MachineName, escapeJson));
            message = message.Replace(SourceIp, Escape(sourceIp?.ToString(), escapeJson));
            if (message.Contains(SourceHostname))
            {
                message = message.Replace(SourceHostname, Escape(GetHostname(sourceIp), escapeJson));
            }
            message = message.Replace(SourceOsGuess, Escape(string.Join(", ", detections.Select(GetSourceOsGuess).Distinct()), escapeJson));
            message = message.Replace(DestinationIp, destinationIps);
            message = message.Replace(OldInterfaceIp, destinationIps);
            message = message.Replace(DestinationMac, destinationMacs);
            message = message.Replace(DestinationServices, Escape(GetDestinationServices(detections), escapeJson));
            message = message.Replace(DetectionCount, Escape(detections.Count.ToString(), escapeJson));

            // A batch only has one kind of detection, so the first detection gives the type.
            message = message.Replace(DetectionType, Escape(GetDetectionType(detections[0]), escapeJson));
            message = message.Replace(LookupName, Escape(string.Join(", ", detections
                .Where(d => d.NamePoisonLookupName != null).Select(d => d.NamePoisonLookupName).Distinct()), escapeJson));
            message = message.Replace(AnsweredAddress, Escape(string.Join(", ", GetAnsweredAddresses(detections)), escapeJson));

            // The detection log goes in last, so nothing in it is taken for a variable.
            message = message.Replace(DetectionLog, detectionLog);
            message = message.Replace(OldConnectionLog, detectionLog);

            return message;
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

        // Returns a one-line description of a detection, for {DETECTION_LOG}.
        private static string GetDetectionLogLine(PacketHeader packetHeader)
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
                case PacketMatch.NamePoison:
                    logText = $"Answered a lookup for {packetHeader.NamePoisonLookupName} over "
                        + $"{JoinWithAnd(packetHeader.NamePoisonProtocolNames)}, on {packetHeader.DestinationIP}";
                    break;
                default:
                    logText = string.Empty;
                    break;
            }
            return $"{packetHeader.Timestamp.ToString(Settings.TimestampFormat)}  {logText}";
        }

        // Returns the services in the detections, each listed once, in ignore rule syntax:
        // TCP ports lowest first, then UDP ports, then icmp. For example, "tcp:22, tcp:443, udp:53, icmp".
        // If there are more than MaxListedServices, the ports are counted instead, such as "1,000 TCP ports, icmp".
        private static string GetDestinationServices(List<PacketHeader> detections)
        {
            List<ushort> tcpPorts = GetDistinctPorts(detections, PacketMatch.TcpConnect);
            List<ushort> udpPorts = GetDistinctPorts(detections, PacketMatch.UdpCommunication);
            bool hasIcmp = detections.Any(d => d.MatchType == PacketMatch.IcmpRequest);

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

        // Returns the destination ports of one type of detection, each listed once.
        private static List<ushort> GetDistinctPorts(List<PacketHeader> detections, PacketMatch matchType)
        {
            return detections
                .Where(d => d.MatchType == matchType)
                .Select(d => d.DestinationPort)
                .Distinct()
                .OrderBy(port => port)
                .ToList();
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

        // The addresses the name poison detections' answers gave, each listed once. Empty for other detections.
        private static IEnumerable<IPAddress> GetAnsweredAddresses(List<PacketHeader> detections)
        {
            return detections
                .Where(d => d.NamePoisonAnswers != null)
                .SelectMany(d => d.NamePoisonAnswers)
                .SelectMany(answer => answer.Addresses)
                .Distinct();
        }

        // The detection's {DETECTION_TYPE}.
        private static string GetDetectionType(PacketHeader header)
        {
            return header.MatchType == PacketMatch.NamePoison ? NamePoisonDetectionType : ConnectionDetectionType;
        }

        // The detection's TTL, or null if it isn't known. IPv6 has no TTL, since the hop limit isn't captured.
        // A name poison detection uses the TTL of an answer from its source IP.
        private static byte? GetTtl(PacketHeader header)
        {
            if (header.MatchType == PacketMatch.NamePoison)
            {
                return header.NamePoisonSourceTtl;
            }
            return header.IsIPv6 ? (byte?)null : header.Ttl;
        }

        // Guesses the source's OS from the packet's TTL. Each OS starts packets at a fixed TTL.
        // Returns "Unknown" when the TTL isn't known.
        private static string GetSourceOsGuess(PacketHeader header)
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
