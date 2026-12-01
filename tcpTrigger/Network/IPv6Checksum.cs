namespace tcpTrigger
{
    // Checks TCP, UDP and ICMPv6 checksums on captured IPv6 packets. Windows doesn't include the IPv6 header,
    // so a packet's protocol is found by checking which protocol's checksum is valid. Each checksum covers
    // a pseudo-header that includes the protocol number, so it's only valid for the packet's real protocol.
    internal static class IPv6Checksum
    {
        // IPv6 protocol numbers (next header values).
        private const byte TcpProtocol = 6;
        private const byte UdpProtocol = 17;
        private const byte IcmpV6Protocol = 58;

        // Returns true if the packet's TCP checksum is valid. The buffer starts at the TCP header and holds
        // the whole packet, length is its size in bytes, and source and destination are 16-byte addresses.
        public static bool IsValidTcp(byte[] buffer, int length, byte[] source, byte[] destination)
        {
            return IsValid(buffer, length, source, destination, TcpProtocol);
        }

        // Returns true if the packet's UDP checksum is valid. Same arguments as IsValidTcp.
        public static bool IsValidUdp(byte[] buffer, int length, byte[] source, byte[] destination)
        {
            return IsValid(buffer, length, source, destination, UdpProtocol);
        }

        // Returns true if the packet's ICMPv6 checksum is valid. Same arguments as IsValidTcp.
        public static bool IsValidIcmpV6(byte[] buffer, int length, byte[] source, byte[] destination)
        {
            return IsValid(buffer, length, source, destination, IcmpV6Protocol);
        }

        // Adds up the pseudo-header (source, destination, length, protocol) and the packet, including its
        // checksum field, as 16-bit words. The total folds to 0xFFFF only if the checksum is right.
        private static bool IsValid(byte[] buffer, int length, byte[] source, byte[] destination, byte protocol)
        {
            uint sum = SumWords(source, source.Length) + SumWords(destination, destination.Length);
            sum += (uint)(length >> 16) + (uint)(length & 0xFFFF);
            sum += protocol;
            sum += SumWords(buffer, length);

            while ((sum >> 16) != 0)
            {
                sum = (sum & 0xFFFF) + (sum >> 16);
            }
            return sum == 0xFFFF;
        }

        // Adds up the bytes as 16-bit words. An odd last byte is padded with a zero.
        private static uint SumWords(byte[] bytes, int count)
        {
            uint sum = 0;
            for (int i = 0; i < count; i += 2)
            {
                int low = i + 1 < count ? bytes[i + 1] : 0;
                sum += (uint)((bytes[i] << 8) | low);
            }
            return sum;
        }
    }
}
