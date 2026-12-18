using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace tcpTrigger.GUI.Validation
{
    internal class IpAddressComparer : IComparer<string>
    {
        public int Compare(string x, string y)
        {
            // IPv4 addresses sort before IPv6 addresses. Only IPv6 addresses contain a colon.
            bool isIPv6X = x.Contains(':');
            bool isIPv6Y = y.Contains(':');
            if (isIPv6X != isIPv6Y)
            {
                return isIPv6X ? 1 : -1;
            }

            int[] startX = isIPv6X ? ParseStartIPv6(x) : ParseStartIPv4(x);
            int[] startY = isIPv6Y ? ParseStartIPv6(y) : ParseStartIPv4(y);
            for (int i = 0; i < startX.Length; i++)
            {
                if (startX[i] != startY[i])
                {
                    return startX[i].CompareTo(startY[i]);
                }
            }

            // Same first address: sort by length, so a single address comes before a range or CIDR block.
            return x.Length.CompareTo(y.Length);
        }

        // The octets of the first address in a range (192.168.0.1-192.168.1.50 or 192.168.0.1-100) or CIDR block
        // (192.168.0.0/24).
        // Anything that isn't a number is 0.
        private static int[] ParseStartIPv4(string ip)
        {
            string[] parts = ip.Split('-', '/')[0].Split('.');
            int[] octets = new int[4];
            for (int i = 0; i < octets.Length && i < parts.Length; i++)
            {
                int.TryParse(parts[i], out octets[i]);
            }
            return octets;
        }

        // The 16 bytes of an IPv6 address, or of the address in a CIDR block (fd00::/8).
        // An address that doesn't parse is all 0.
        private static int[] ParseStartIPv6(string ip)
        {
            int[] bytes = new int[16];
            if (IPAddress.TryParse(ip.Split('/')[0], out IPAddress address))
            {
                byte[] addressBytes = address.GetAddressBytes();
                for (int i = 0; i < bytes.Length; i++)
                {
                    bytes[i] = addressBytes[i];
                }
            }
            return bytes;
        }
    }
}
