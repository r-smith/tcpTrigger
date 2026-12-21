using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace tcpTrigger
{
    // IP protocol numbers, as found in byte 9 of the IP header.
    internal enum Protocol
    {
        Icmp = 1,
        Tcp = 6,
        Udp = 17,
        Unknown = -1
    }

    // The detection rule a packet matched.
    internal enum PacketMatch
    {
        IcmpRequest,
        TcpConnect,
        UdpCommunication,
        NamePoisoning,
        None
    }

    // ICMP message types that tcpTrigger detects.
    internal enum IcmpTypeCode
    {
        Ping = 8,
        Timestamp = 13,
        Information = 15,
        Netmask = 17
    }

    // The fields tcpTrigger reads from a captured packet's IP/TCP/UDP/ICMP headers.
    internal class PacketHeader
    {
        // The packet's addresses, read as numbers. IPv4 only.
        public uint SourceAddress { get; set; }
        public uint DestinationAddress { get; set; }

        // True for an IPv6 packet. Its addresses are only in SourceIP and DestinationIP.
        public bool IsIPv6 { get; set; }

        // For IPv4, set only when the packet is queued as a detection. Always set for IPv6.
        public IPAddress SourceIP { get; set; }
        public IPAddress DestinationIP { get; set; }

        public ushort SourcePort { get; set; }
        public ushort DestinationPort { get; set; }
        public PhysicalAddress DestinationMac { get; set; }
        public string DestinationMacAsString => BitConverter.ToString(DestinationMac.GetAddressBytes());
        public byte Ttl { get; set; }
        public byte TcpFlags { get; set; }
        public byte IcmpType { get; set; }
        public Protocol ProtocolType { get; set; }
        public PacketMatch MatchType { get; set; }

        // The time the packet was captured. Set only when the packet is queued as a detection.
        public DateTime Timestamp { get; set; }

        // For a name poisoning detection: the name that was looked up, and every answer to the lookup.
        public string NamePoisoningLookupName { get; set; }
        public List<NamePoisoningAnswer> NamePoisoningAnswers { get; set; }

        // For a name poisoning detection: the TTL of an answer from SourceIP, or null if none of its answers has one.
        public byte? NamePoisoningSourceTtl =>
            NamePoisoningAnswers?.Find(answer => answer.Source.Equals(SourceIP) && answer.Ttl.HasValue)?.Ttl;

        // For a name poisoning detection: the protocols that answered, each listed once. Ordered as: NetBIOS, LLMNR, mDNS.
        public List<string> NamePoisoningProtocolNames =>
            NamePoisoningAnswers?.OrderBy(answer => answer.Protocol).Select(answer => answer.ProtocolName).Distinct().ToList();

        // The names of the TCP flags that are set, such as "SYN,ECE".
        public string TcpFlagNames
        {
            get
            {
                StringBuilder flags = new StringBuilder();

                if ((TcpFlags & 0x01) != 0) { flags.Append("FIN,"); }
                if ((TcpFlags & 0x02) != 0) { flags.Append("SYN,"); }
                if ((TcpFlags & 0x04) != 0) { flags.Append("RST,"); }
                if ((TcpFlags & 0x08) != 0) { flags.Append("PSH,"); }
                if ((TcpFlags & 0x10) != 0) { flags.Append("ACK,"); }
                if ((TcpFlags & 0x20) != 0) { flags.Append("URG,"); }
                if ((TcpFlags & 0x40) != 0) { flags.Append("ECE,"); }
                if ((TcpFlags & 0x80) != 0) { flags.Append("CWR,"); }

                return flags.ToString().TrimEnd(',');
            }
        }

        // The protocol of the rule the packet matched: "ICMP", "TCP", "UDP", or "None" if it didn't match.
        public string MatchTypeName
        {
            get
            {
                switch (MatchType)
                {
                    case PacketMatch.IcmpRequest:
                        return "ICMP";
                    case PacketMatch.TcpConnect:
                        return "TCP";
                    case PacketMatch.UdpCommunication:
                        return "UDP";
                    default:
                        return "None";
                }
            }
        }

        // The name of the ICMP type, such as "ping", or its type code if it has no name.
        public string IcmpTypeName => Enum.GetName(typeof(IcmpTypeCode), IcmpType)?.ToLowerInvariant() ?? IcmpType.ToString();

        // Reads the header fields from a captured packet. The buffer starts with the IP header,
        // and length is the number of bytes received.
        public PacketHeader(byte[] buffer, int length)
        {
            MatchType = PacketMatch.None;

            // Read the protocol number - byte 9.
            ProtocolType = GetProtocolFromByte(buffer[9]);

            // Only TCP, UDP, and ICMP packets are read.
            if (ProtocolType == Protocol.Unknown)
            {
                return;
            }

            // Read the IP header length from the low 4 bits of byte 0 (the high 4 bits are the IP version).
            // The value is a count of 32-bit words, so multiply by 4 for the length in bytes (at most 60).
            int headerLength = (buffer[0] & 0x0F) * 4;

            // Bytes read after the IP header: the TCP ports and flags, the UDP ports, or the ICMP type.
            int transportLength = ProtocolType == Protocol.Tcp ? 14 : ProtocolType == Protocol.Udp ? 4 : 1;

            // A packet too short for these fields is treated as unknown, so it's never matched. Fragments don't need
            // checking: raw sockets receive packets already reassembled, so fragments are never seen here.
            if (headerLength < 20 || length < headerLength + transportLength)
            {
                ProtocolType = Protocol.Unknown;
                return;
            }

            // Read the time to live - byte 8 (8 bits).
            Ttl = buffer[8];

            // Read the source IP address - bytes 12 to 15 (32 bits).
            SourceAddress = ((uint)buffer[12] << 24) | ((uint)buffer[13] << 16) | ((uint)buffer[14] << 8) | buffer[15];

            // Read the destination IP address - bytes 16 to 19 (32 bits).
            DestinationAddress = ((uint)buffer[16] << 24) | ((uint)buffer[17] << 16) | ((uint)buffer[18] << 8) | buffer[19];

            ReadTransportFields(buffer, headerLength);
        }

        // Creates a name poisoning detection from one network adapter's answers to a lookup, in the order they arrived.
        // Its time is when the first answer arrived. Its source IP is the first IPv4 address that answered, or the
        // first IPv6 address if only IPv6 answered. Its destination is where that source's first answer arrived.
        public PacketHeader(string lookupName, List<NamePoisoningAnswer> answers)
        {
            NamePoisoningAnswer sourceAnswer = answers.Find(answer => answer.Source.AddressFamily == AddressFamily.InterNetwork)
                ?? answers[0];

            MatchType = PacketMatch.NamePoisoning;
            ProtocolType = Protocol.Udp;
            NamePoisoningLookupName = lookupName;
            NamePoisoningAnswers = answers;
            Timestamp = answers[0].Time;
            SourceIP = sourceAnswer.Source;
            DestinationIP = sourceAnswer.Destination;
            DestinationMac = sourceAnswer.Interface.MacAddress;
            IsIPv6 = SourceIP.AddressFamily == AddressFamily.InterNetworkV6;

            // Ignore rules compare IPv4 addresses as numbers.
            if (!IsIPv6)
            {
                SourceAddress = IPv4Address.ToNumber(SourceIP);
                DestinationAddress = IPv4Address.ToNumber(DestinationIP);
            }
        }

        // Reads the header fields from a captured IPv6 packet. Windows doesn't include the IPv6 header, so the
        // buffer starts at the TCP or ICMPv6 header, and the listener supplies the protocol and addresses.
        // The listener has already checked the packet's length. There's no hop limit (TTL) to read.
        public PacketHeader(byte[] buffer, Protocol protocol, IPAddress source, IPAddress destination)
        {
            const byte IcmpV6EchoRequest = 128;

            MatchType = PacketMatch.None;
            IsIPv6 = true;
            ProtocolType = protocol;
            SourceIP = source;
            DestinationIP = destination;

            ReadTransportFields(buffer, 0);

            // ICMPv6 numbers its echo request 128, where IPv4 uses 8. It's recorded as a ping,
            // so it's matched and logged the same way as an IPv4 ping.
            if (ProtocolType == Protocol.Icmp && IcmpType == IcmpV6EchoRequest)
            {
                IcmpType = (byte)IcmpTypeCode.Ping;
            }
        }

        // Reads the ICMP type, the TCP ports and flags, or the UDP ports. Offset is where the
        // TCP, UDP or ICMP header starts in the buffer.
        private void ReadTransportFields(byte[] buffer, int offset)
        {
            switch (ProtocolType)
            {
                case Protocol.Icmp:
                    // Read the ICMP Type field - starting at byte [offset] + 0 (8 bits).
                    IcmpType = buffer[offset];
                    break;

                case Protocol.Tcp:
                    // Read the TCP source port - starting at byte [offset] + 0 (16 bits).
                    SourcePort = (ushort)IPAddress.NetworkToHostOrder(BitConverter.ToInt16(buffer, offset));

                    // Read the TCP destination port - starting at byte [offset] + 2 (16 bits).
                    DestinationPort = (ushort)IPAddress.NetworkToHostOrder(BitConverter.ToInt16(buffer, offset + 2));

                    // Read the TCP flag fields - eight 1-bit flags starting at byte [offset] + 13
                    // (The ECN nonce (NS) flag in the previous byte isn't read.)
                    TcpFlags = buffer[offset + 13];
                    break;

                case Protocol.Udp:
                    // Read the UDP source port - starting at byte [offset] + 0 (16 bits).
                    SourcePort = (ushort)IPAddress.NetworkToHostOrder(BitConverter.ToInt16(buffer, offset));

                    // Read the UDP destination port - starting at byte [offset] + 2 (16 bits).
                    DestinationPort = (ushort)IPAddress.NetworkToHostOrder(BitConverter.ToInt16(buffer, offset + 2));
                    break;
            }
        }

        // Returns the protocol for an IP protocol number, or Unknown if it isn't ICMP, TCP or UDP.
        private Protocol GetProtocolFromByte(byte b)
        {
            switch (b)
            {
                case (int)Protocol.Icmp:
                    return Protocol.Icmp;
                case (int)Protocol.Tcp:
                    return Protocol.Tcp;
                case (int)Protocol.Udp:
                    return Protocol.Udp;
                default:
                    return Protocol.Unknown;
            }
        }
    }
}
