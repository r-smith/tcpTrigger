using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace tcpTrigger.GUI.Services
{
    // This computer's own IP addresses, used as a hint next to a destination address box.
    internal static class LocalAddresses
    {
        // The IPv4 and IPv6 addresses of network interfaces that are up, not counting loopback.
        // IPv4 addresses come first. IPv6 addresses don't include a zone ID (the %11 in fe80::1%11).
        // Returns an empty list if the interfaces can't be read.
        public static List<string> GetAll()
        {
            try
            {
                return NetworkInterface.GetAllNetworkInterfaces()
                    .Where(nic => nic.OperationalStatus == OperationalStatus.Up
                        && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                    .SelectMany(nic => nic.GetIPProperties().UnicastAddresses)
                    .Select(unicast => unicast.Address)
                    .Where(address => address.AddressFamily == AddressFamily.InterNetwork
                        || address.AddressFamily == AddressFamily.InterNetworkV6)
                    .OrderBy(address => address.AddressFamily == AddressFamily.InterNetworkV6)
                    .Select(address => new IPAddress(address.GetAddressBytes()).ToString())
                    .Distinct()
                    .ToList();
            }
            catch (NetworkInformationException)
            {
                return new List<string>();
            }
        }
    }
}
