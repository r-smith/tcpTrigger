using System;
using System.Net;

namespace tcpTrigger
{
    // Builds UDP packets for sending from raw sockets. Windows uses ports 137 (NetBIOS) and 5353 (mDNS)
    // when those protocols are enabled, so a normal socket can't send from them, but a raw socket can.
    internal static class RawUdpPacket
    {
        private const int IPv4HeaderLength = 20;
        private const int UdpHeaderLength = 8;
        private const byte UdpProtocol = 17;

        // A complete IPv4 packet: IP header, UDP header and data, with both checksums. It's sent from a raw socket
        // with the IP header included. Windows numbers its packets with a counter for each destination, so the
        // caller passes in the identification to use.
        public static byte[] BuildIPv4(IPAddress source, IPAddress destination, byte ttl, ushort identification,
            int sourcePort, int destinationPort, byte[] data)
        {
            byte[] sourceBytes = source.GetAddressBytes();
            byte[] destinationBytes = destination.GetAddressBytes();
            byte[] packet = new byte[IPv4HeaderLength + UdpHeaderLength + data.Length];

            // IP header. Type of service, flags and fragment offset stay 0, as in packets Windows sends.
            packet[0] = 0x45; // Version 4, header length 20 bytes
            WriteUInt16(packet, 2, packet.Length);
            WriteUInt16(packet, 4, identification);
            packet[8] = ttl;
            packet[9] = UdpProtocol;
            Buffer.BlockCopy(sourceBytes, 0, packet, 12, 4);
            Buffer.BlockCopy(destinationBytes, 0, packet, 16, 4);
            WriteUInt16(packet, 10, FinishChecksum(SumWords(packet, 0, IPv4HeaderLength)));

            // UDP header and data. The checksum covers a pseudo-header: the addresses, protocol and UDP length.
            int udpLength = UdpHeaderLength + data.Length;
            WriteUdp(packet, IPv4HeaderLength, sourcePort, destinationPort, data);
            uint sum = SumWords(sourceBytes, 0, 4) + SumWords(destinationBytes, 0, 4) + UdpProtocol + (uint)udpLength;
            sum += SumWords(packet, IPv4HeaderLength, udpLength);
            WriteUInt16(packet, IPv4HeaderLength + 6, FinishUdpChecksum(sum));
            return packet;
        }

        // The UDP header and data, for an IPv6 raw socket with protocol UDP. Windows adds the IPv6 header.
        // The addresses are only used for the checksum, which covers a pseudo-header: the addresses,
        // UDP length and protocol.
        public static byte[] BuildIPv6(IPAddress source, IPAddress destination, int sourcePort, int destinationPort, byte[] data)
        {
            byte[] packet = new byte[UdpHeaderLength + data.Length];
            WriteUdp(packet, 0, sourcePort, destinationPort, data);

            uint sum = SumWords(source.GetAddressBytes(), 0, 16) + SumWords(destination.GetAddressBytes(), 0, 16);
            sum += (uint)packet.Length + UdpProtocol;
            sum += SumWords(packet, 0, packet.Length);
            WriteUInt16(packet, 6, FinishUdpChecksum(sum));
            return packet;
        }

        // Writes the UDP header, with the checksum left at 0, followed by the data.
        private static void WriteUdp(byte[] packet, int offset, int sourcePort, int destinationPort, byte[] data)
        {
            WriteUInt16(packet, offset, sourcePort);
            WriteUInt16(packet, offset + 2, destinationPort);
            WriteUInt16(packet, offset + 4, UdpHeaderLength + data.Length);
            Buffer.BlockCopy(data, 0, packet, offset + UdpHeaderLength, data.Length);
        }

        // Adds up the bytes as 16-bit words. An odd last byte is padded with a zero.
        private static uint SumWords(byte[] bytes, int offset, int count)
        {
            uint sum = 0;
            for (int i = 0; i < count; i += 2)
            {
                int low = i + 1 < count ? bytes[offset + i + 1] : 0;
                sum += (uint)((bytes[offset + i] << 8) | low);
            }
            return sum;
        }

        // Folds the sum to 16 bits and inverts it.
        private static int FinishChecksum(uint sum)
        {
            while ((sum >> 16) != 0)
            {
                sum = (sum & 0xFFFF) + (sum >> 16);
            }
            return (int)(~sum & 0xFFFF);
        }

        // A UDP checksum that works out to 0 is sent as 0xFFFF, since 0 means the packet has no checksum.
        private static int FinishUdpChecksum(uint sum)
        {
            int checksum = FinishChecksum(sum);
            return checksum == 0 ? 0xFFFF : checksum;
        }

        private static void WriteUInt16(byte[] buffer, int offset, int value)
        {
            buffer[offset] = (byte)(value >> 8);
            buffer[offset + 1] = (byte)value;
        }
    }
}
