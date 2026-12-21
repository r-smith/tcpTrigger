namespace tcpTrigger
{
    // Decides whether a captured packet matches the configured detection rules.
    internal static class PacketMatcher
    {
        // Returns the type of match for an IPv4 packet, or PacketMatch.None if the packet doesn't match any rule.
        public static PacketMatch GetMatchType(PacketHeader header)
        {
            if (DoesPacketMatchIcmp(header))
            {
                return PacketMatch.IcmpRequest;
            }
            if (DoesPacketMatchTcp(header))
            {
                return PacketMatch.TcpConnect;
            }
            if (DoesPacketMatchUdp(header))
            {
                return PacketMatch.UdpCommunication;
            }
            return PacketMatch.None;
        }

        // Returns the type of match for an IPv6 packet, or PacketMatch.None if the packet doesn't match any rule.
        // Only TCP connection attempts and ICMP pings are detected over IPv6, not UDP.
        public static PacketMatch GetMatchTypeIPv6(PacketHeader header)
        {
            if (Settings.IsDetectIcmpEnabled
                && header.ProtocolType == Protocol.Icmp
                && header.IcmpType == (int)IcmpTypeCode.Ping)
            {
                return PacketMatch.IcmpRequest;
            }
            if (Settings.IsDetectTcpEnabled
                && header.ProtocolType == Protocol.Tcp
                && Settings.TcpPortsToMonitor.Contains(header.DestinationPort)
                && IsConnectionAttempt(header.TcpFlags))
            {
                return PacketMatch.TcpConnect;
            }
            return PacketMatch.None;
        }

        private static bool DoesPacketMatchIcmp(PacketHeader header)
        {
            return Settings.IsDetectIcmpEnabled
                && header.ProtocolType == Protocol.Icmp
                && (header.IcmpType == (int)IcmpTypeCode.Ping
                    || header.IcmpType == (int)IcmpTypeCode.Timestamp
                    || header.IcmpType == (int)IcmpTypeCode.Information
                    || header.IcmpType == (int)IcmpTypeCode.Netmask);
        }

        private static bool DoesPacketMatchTcp(PacketHeader header)
        {
            return Settings.IsDetectTcpEnabled
                && header.ProtocolType == Protocol.Tcp
                && Settings.TcpPortsToMonitor.Contains(header.DestinationPort)
                && IsConnectionAttempt(header.TcpFlags);
        }

        private static bool DoesPacketMatchUdp(PacketHeader header)
        {
            return Settings.IsDetectUdpEnabled
                && header.ProtocolType == Protocol.Udp
                && Settings.UdpPortsToMonitor.Contains(header.DestinationPort);
        }

        // Returns the first ignore rule the detection matches, or null if it matches none. Checked after a packet
        // matches a detection type, and for each name poisoning detection.
        public static IgnoreRule FindIgnoreRule(PacketHeader header)
        {
            foreach (IgnoreRule rule in Settings.IgnoreRules)
            {
                if (rule.Matches(header))
                {
                    return rule;
                }
            }
            return null;
        }

        // Returns true if the TCP flags indicate a connection attempt or probe: ACK and RST are not set.
        // Every packet after the first SYN has ACK set, including the FIN that closes a connection.
        private static bool IsConnectionAttempt(byte tcpFlags)
        {
            const byte RST = 0x04;
            const byte ACK = 0x10;

            return (tcpFlags & (ACK | RST)) == 0;
        }
    }

}
