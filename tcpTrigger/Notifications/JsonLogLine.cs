using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Text;

namespace tcpTrigger
{
    // Formats a detection as single-line JSON objects, for the log file and syslog.
    internal static class JsonLogLine
    {
        // ISO 8601 with UTC offset, such as 2026-11-05T09:54:42.516-08:00.
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffzzz";

        // Returns the detection's log lines. Most detections have one line. A name poisoning detection has a line for each
        // address in its answers, and a line for each answer with no address.
        public static List<string> BuildLines(PacketHeader packetHeader)
        {
            if (packetHeader.MatchType != PacketMatch.NamePoisoning)
            {
                return new List<string> { Build(packetHeader) };
            }

            List<string> lines = new List<string>();
            foreach (NamePoisoningAnswer answer in packetHeader.NamePoisoningAnswers)
            {
                if (answer.Addresses.Count == 0)
                {
                    lines.Add(BuildNamePoisoning(packetHeader.NamePoisoningLookupName, answer, null));
                }
                foreach (IPAddress address in answer.Addresses)
                {
                    lines.Add(BuildNamePoisoning(packetHeader.NamePoisoningLookupName, answer, address));
                }
            }
            return lines;
        }

        // Returns the packet's details as a single-line JSON object, with no trailing line ending.
        private static string Build(PacketHeader packetHeader)
        {
            bool hasPorts = packetHeader.MatchType == PacketMatch.TcpConnect
                || packetHeader.MatchType == PacketMatch.UdpCommunication;

            StringBuilder json = new StringBuilder("{");
            AppendField(json, "time", packetHeader.Timestamp.ToString(TimeFormat, CultureInfo.InvariantCulture));
            AppendField(json, "sensor_name", Environment.MachineName);
            AppendField(json, "event_type", "connection");
            AppendField(json, "protocol", packetHeader.MatchTypeName.ToLowerInvariant());

            AppendField(json, "source_ip", packetHeader.SourceIP.ToString());
            if (hasPorts)
            {
                AppendField(json, "source_port", packetHeader.SourcePort);
            }

            AppendField(json, "destination_ip", packetHeader.DestinationIP.ToString());
            if (hasPorts)
            {
                AppendField(json, "destination_port", packetHeader.DestinationPort);
            }

            // IPv6 has no TTL field, since the hop limit isn't captured.
            if (!packetHeader.IsIPv6)
            {
                AppendField(json, "ttl", packetHeader.Ttl);
            }

            if (packetHeader.MatchType == PacketMatch.TcpConnect)
            {
                AppendField(json, "tcp_flags", packetHeader.TcpFlagNames);
            }

            if (packetHeader.MatchType == PacketMatch.IcmpRequest)
            {
                AppendField(json, "icmp_type", packetHeader.IcmpTypeName);
            }
            json.Append('}');

            return json.ToString();
        }

        // Returns one address from an answer to a name poisoning lookup as a single-line JSON object,
        // with no trailing line ending. address is null for an answer with no address.
        private static string BuildNamePoisoning(string lookupName, NamePoisoningAnswer answer, IPAddress address)
        {
            StringBuilder json = new StringBuilder("{");
            AppendField(json, "time", answer.Time.ToString(TimeFormat, CultureInfo.InvariantCulture));
            AppendField(json, "sensor_name", Environment.MachineName);
            AppendField(json, "event_type", "name_poisoning");
            AppendField(json, "protocol", answer.ProtocolName.ToLowerInvariant());
            AppendField(json, "source_ip", answer.Source.ToString());
            AppendField(json, "destination_ip", answer.Destination.ToString());
            AppendField(json, "lookup_name", lookupName);
            if (address != null)
            {
                AppendField(json, "answered_address", address.ToString());
            }

            // Only answers caught by the IPv4 listener have a TTL.
            if (answer.Ttl.HasValue)
            {
                AppendField(json, "ttl", answer.Ttl.Value);
            }
            json.Append('}');

            return json.ToString();
        }

        // Appends a "name":"value" field, escaping the value as JSON requires.
        private static void AppendField(StringBuilder json, string name, string value)
        {
            AppendName(json, name);
            json.Append('"');
            foreach (char c in value ?? string.Empty)
            {
                // JSON requires escaping quotation marks, backslashes, and the control characters (U+0000 to U+001F).
                switch (c)
                {
                    // These characters get a two-character escape sequence, such as "\n".
                    case '"': json.Append("\\\""); break;
                    case '\\': json.Append("\\\\"); break;
                    case '\n': json.Append("\\n"); break;
                    case '\r': json.Append("\\r"); break;
                    case '\t': json.Append("\\t"); break;
                    default:
                        // Other control characters are escaped as \u and four hex digits.
                        // All other characters are written as-is.
                        if (c < ' ')
                        {
                            json.Append("\\u").Append(((int)c).ToString("x4"));
                        }
                        else
                        {
                            json.Append(c);
                        }
                        break;
                }
            }
            json.Append('"');
        }

        // Appends a "name":number field.
        private static void AppendField(StringBuilder json, string name, int value)
        {
            AppendName(json, name);
            json.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        // Appends the field name, with a comma before every field except the first.
        private static void AppendName(StringBuilder json, string name)
        {
            if (json.Length > 1)
            {
                json.Append(',');
            }
            json.Append('"').Append(name).Append("\":");
        }
    }
}
