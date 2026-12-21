using System.Collections.Generic;
using System.Text;

namespace tcpTrigger
{
    // Builds the name lookups sent for name poisoning detection, in the same format as Windows Server 2022.
    // These are only the lookup messages. The IP and UDP headers are added when they're sent.
    internal static class NamePoisoningQuery
    {
        // DNS record types for LLMNR and mDNS lookups: an IPv4 address (A) or an IPv6 address (AAAA).
        public const ushort RecordTypeA = 1;
        public const ushort RecordTypeAaaa = 28;

        // The NetBIOS suffix for a file server name.
        private const byte NetbiosServerSuffix = 0x20;

        // A NetBIOS name query for the name with the file server suffix, <20>.
        // Flags 0x0110 mark it as a broadcast query.
        public static byte[] BuildNetbios(ushort transactionId, string name)
        {
            List<byte> query = new List<byte>();
            AddHeader(query, transactionId, 0x0110);

            // The name is uppercase and padded with spaces to 15 characters, then the suffix.
            // Each of those 16 bytes is written as two letters: 'A' plus each half of the byte.
            byte[] nameBytes = new byte[16];
            Encoding.ASCII.GetBytes(name.ToUpperInvariant().PadRight(15), 0, 15, nameBytes, 0);
            nameBytes[15] = NetbiosServerSuffix;

            query.Add(32);
            foreach (byte b in nameBytes)
            {
                query.Add((byte)('A' + (b >> 4)));
                query.Add((byte)('A' + (b & 0x0F)));
            }
            query.Add(0);

            AddUInt16(query, 0x0020); // Type: NB
            AddUInt16(query, 0x0001); // Class: IN
            return query.ToArray();
        }

        // An LLMNR query for the name, as it's written in the config.
        public static byte[] BuildLlmnr(ushort transactionId, string name, ushort recordType)
        {
            return BuildDnsQuery(transactionId, recordType, name);
        }

        // An mDNS query for the name followed by .local. mDNS queries always have transaction ID 0.
        public static byte[] BuildMdns(string name, ushort recordType)
        {
            return BuildDnsQuery(0, recordType, name, "local");
        }

        // A DNS-format query with flags 0 and one question for the name made of these labels, class IN.
        private static byte[] BuildDnsQuery(ushort transactionId, ushort recordType, params string[] labels)
        {
            List<byte> query = new List<byte>();
            AddHeader(query, transactionId, 0x0000);

            foreach (string label in labels)
            {
                byte[] labelBytes = Encoding.ASCII.GetBytes(label);
                query.Add((byte)labelBytes.Length);
                query.AddRange(labelBytes);
            }
            query.Add(0);

            AddUInt16(query, recordType);
            AddUInt16(query, 0x0001); // Class: IN
            return query.ToArray();
        }

        // The 12-byte header for a query with one question and no other records.
        private static void AddHeader(List<byte> query, ushort transactionId, ushort flags)
        {
            AddUInt16(query, transactionId);
            AddUInt16(query, flags);
            AddUInt16(query, 1); // Questions
            AddUInt16(query, 0); // Answers
            AddUInt16(query, 0); // Authority records
            AddUInt16(query, 0); // Additional records
        }

        private static void AddUInt16(List<byte> query, ushort value)
        {
            query.Add((byte)(value >> 8));
            query.Add((byte)value);
        }
    }
}
