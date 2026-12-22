using System;
using System.Collections.Generic;
using System.Net;
using System.Text;

namespace tcpTrigger
{
    // The protocols a name poisoning lookup is sent over.
    internal enum NamePoisoningProtocol
    {
        Netbios,
        Llmnr,
        Mdns
    }

    // An answer to a name poisoning lookup, and the methods that read one from a packet.
    internal class NamePoisoningAnswer
    {
        // The most addresses read from one answer. A poisoner normally answers with one.
        private const int MaxAddresses = 8;

        public NamePoisoningProtocol Protocol { get; }

        // The protocol's name as it's usually written: "NetBIOS", "LLMNR" or "mDNS".
        public string ProtocolName
        {
            get
            {
                switch (Protocol)
                {
                    case NamePoisoningProtocol.Netbios:
                        return "NetBIOS";
                    case NamePoisoningProtocol.Llmnr:
                        return "LLMNR";
                    default:
                        return "mDNS";
                }
            }
        }

        // The address the answer came from.
        public IPAddress Source { get; }

        // The addresses in the answer: where the answer says the name is.
        public List<IPAddress> Addresses { get; }

        // When the answer arrived.
        public DateTime Time { get; }

        // The answer packet's TTL. Only known for IPv4 answers caught by a packet listener, so null for LLMNR
        // and IPv6 answers.
        public byte? Ttl { get; }

        // The network interface the answer arrived on.
        public TcpTriggerInterface Interface { get; }

        // The address the answer was sent to: the interface's address that the lookup was sent from.
        // Stored without a zone ID.
        public IPAddress Destination { get; }

        public NamePoisoningAnswer(NamePoisoningProtocol protocol, IPAddress source, List<IPAddress> addresses, byte? ttl,
            TcpTriggerInterface receivedOn)
        {
            Protocol = protocol;
            Source = source;
            Addresses = addresses;
            Time = DateTime.Now;
            Ttl = ttl;
            Interface = receivedOn;
            Destination = new IPAddress(receivedOn.IP.GetAddressBytes());
        }

        // Reads a NetBIOS answer to the lookup. Returns the addresses in it, or null if the packet isn't
        // an answer to this lookup.
        public static List<IPAddress> ReadNetbios(byte[] buffer, int offset, int length, string name, ushort transactionId)
        {
            // The header, name, type, class, TTL and data length take 56 bytes.
            if (length < 56 || !IsAnswer(buffer, offset, length, transactionId))
            {
                return null;
            }

            // A NetBIOS answer has no question. The answer's name is 32 letters, two for each of its 16 bytes:
            // 15 characters padded with spaces, then the suffix.
            int position = offset + 12;
            if (buffer[position] != 32)
            {
                return null;
            }
            byte[] nameBytes = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                int high = buffer[position + 1 + i * 2] - 'A';
                int low = buffer[position + 2 + i * 2] - 'A';
                nameBytes[i] = (byte)((high << 4) | low);
            }
            string answerName = Encoding.ASCII.GetString(nameBytes, 0, 15).TrimEnd();
            string lookupName = name.Length > 15 ? name.Substring(0, 15) : name;
            if (!string.Equals(answerName, lookupName, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            // After the name: type, class, TTL and data length, then 6 bytes per address:
            // 2 bytes of flags and the IPv4 address.
            position += 34;
            int dataLength = ReadUInt16(buffer, position + 8);
            position += 10;
            List<IPAddress> addresses = new List<IPAddress>();
            for (int i = 0; i + 6 <= dataLength && position + i + 6 <= offset + length; i += 6)
            {
                addresses.Add(new IPAddress(new byte[]
                {
                    buffer[position + i + 2], buffer[position + i + 3], buffer[position + i + 4], buffer[position + i + 5]
                }));
                if (addresses.Count == MaxAddresses)
                {
                    break;
                }
            }
            return addresses;
        }

        // Reads an LLMNR answer to the lookup. Returns the addresses in it, or null if the packet isn't
        // an answer to this lookup. The list is empty for an answer with no addresses.
        public static List<IPAddress> ReadLlmnr(byte[] buffer, int offset, int length, string name, ushort transactionId)
        {
            return ReadDnsAnswer(buffer, offset, length, name, transactionId);
        }

        // Reads an mDNS answer to the lookup. mDNS answers have transaction ID 0, and their name ends with .local.
        // Returns the addresses in it, or null if the packet isn't an answer to this lookup. Every mDNS answer has the
        // same ID, so only one with an address for the name counts.
        public static List<IPAddress> ReadMdns(byte[] buffer, int offset, int length, string name)
        {
            List<IPAddress> addresses = ReadDnsAnswer(buffer, offset, length, name + ".local", 0);
            return addresses != null && addresses.Count > 0 ? addresses : null;
        }

        // Reads the A and AAAA records for the name in a DNS-format answer. Returns null if the packet isn't an answer
        // with that transaction ID, or an empty list if it has no address records for the name.
        private static List<IPAddress> ReadDnsAnswer(byte[] buffer, int offset, int length, string name, ushort transactionId)
        {
            if (!IsAnswer(buffer, offset, length, transactionId))
            {
                return null;
            }

            int questionCount = ReadUInt16(buffer, offset + 4);
            int recordCount = ReadUInt16(buffer, offset + 6) + ReadUInt16(buffer, offset + 8) + ReadUInt16(buffer, offset + 10);
            int position = offset + 12;
            int end = offset + length;

            // Skip the questions: each is a name, type and class.
            for (int i = 0; i < questionCount; i++)
            {
                if (ReadName(buffer, offset, end, ref position) == null)
                {
                    return null;
                }
                position += 4;
            }

            // Each record is a name, type, class, TTL and data length, then the data.
            List<IPAddress> addresses = new List<IPAddress>();
            for (int i = 0; i < recordCount && position < end; i++)
            {
                string recordName = ReadName(buffer, offset, end, ref position);
                if (recordName == null || position + 10 > end)
                {
                    return null;
                }
                int type = ReadUInt16(buffer, position);
                int dataLength = ReadUInt16(buffer, position + 8);
                int data = position + 10;
                position = data + dataLength;
                if (position > end || !string.Equals(recordName, name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if ((type == NamePoisoningQuery.RecordTypeA && dataLength == 4)
                    || (type == NamePoisoningQuery.RecordTypeAaaa && dataLength == 16))
                {
                    byte[] address = new byte[dataLength];
                    Buffer.BlockCopy(buffer, data, address, 0, dataLength);
                    addresses.Add(new IPAddress(address));
                    if (addresses.Count == MaxAddresses)
                    {
                        break;
                    }
                }
            }
            return addresses;
        }

        // True if the packet has a full header, is an answer (not a query), and has the transaction ID.
        private static bool IsAnswer(byte[] buffer, int offset, int length, ushort transactionId)
        {
            return length >= 12
                && ReadUInt16(buffer, offset) == transactionId
                && (buffer[offset + 2] & 0x80) != 0;
        }

        // Reads a DNS name at the position, with its labels joined by dots, and moves the position past it.
        // A name can end with a pointer to a name earlier in the message, which saves repeating it.
        // Returns null if the name runs past the end of the message.
        private static string ReadName(byte[] buffer, int messageStart, int messageEnd, ref int position)
        {
            StringBuilder name = new StringBuilder();
            int current = position;
            bool hasJumped = false;

            // A limit on labels and pointers, so a bad pointer loop can't run forever.
            for (int steps = 0; steps < 128; steps++)
            {
                if (current >= messageEnd)
                {
                    return null;
                }

                int labelLength = buffer[current];
                if (labelLength == 0)
                {
                    if (!hasJumped)
                    {
                        position = current + 1;
                    }
                    return name.ToString();
                }

                // A pointer: the top two bits are set, and the other 14 bits are the offset from the message start.
                if ((labelLength & 0xC0) == 0xC0)
                {
                    if (current + 1 >= messageEnd)
                    {
                        return null;
                    }
                    if (!hasJumped)
                    {
                        position = current + 2;
                        hasJumped = true;
                    }
                    current = messageStart + (((labelLength & 0x3F) << 8) | buffer[current + 1]);
                    continue;
                }

                if (current + 1 + labelLength > messageEnd)
                {
                    return null;
                }
                if (name.Length > 0)
                {
                    name.Append('.');
                }
                name.Append(Encoding.ASCII.GetString(buffer, current + 1, labelLength));
                current += 1 + labelLength;
            }
            return null;
        }

        private static int ReadUInt16(byte[] buffer, int offset)
        {
            return (buffer[offset] << 8) | buffer[offset + 1];
        }
    }
}
