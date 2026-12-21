using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace tcpTrigger
{
    // Compares interfaces to detect network changes. Entries are equal when they have the same bind address
    // and MAC address and, for IPv4, the same list of addresses, so adding or removing a secondary IPv4 address
    // is logged. An IPv6 entry's other addresses aren't compared, so Windows replacing a temporary IPv6 address
    // isn't logged. Any address change still restarts the listeners, which picks up the new addresses.
    internal class TcpTriggerInterfaceComparer : IEqualityComparer<TcpTriggerInterface>
    {
        public bool Equals(TcpTriggerInterface x, TcpTriggerInterface y)
        {
            return x.IP.Equals(y.IP)
                && x.MacAddress.Equals(y.MacAddress)
                && x.IPv4Addresses.SequenceEqual(y.IPv4Addresses);
        }

        public int GetHashCode(TcpTriggerInterface obj)
        {
            return obj.IP.GetHashCode();
        }
    }

    // A network adapter's IPv4 or IPv6 addresses that tcpTrigger can monitor.
    // An adapter has one of these for its IPv4 addresses, and one for its IPv6 addresses when IPv6 is monitored.
    internal class TcpTriggerInterface
    {
        // The network adapter's ID, as reported by Windows.
        public string Guid { get; }

        // The address the entry's listener binds to: the adapter's first IPv4 address, or for an IPv6 entry,
        // its link-local address.
        public IPAddress IP { get; }

        // True for an IPv6 entry.
        public bool IsIPv6 => IP.AddressFamily == AddressFamily.InterNetworkV6;

        // All the adapter's IPv4 addresses. Empty for an IPv6 entry.
        public List<IPAddress> IPv4Addresses { get; }

        // The IPv4 addresses as numbers, for checking the destination of IPv4 packets.
        private readonly uint[] _ipv4Numbers;

        // The broadcast address of the first IPv4 address's subnet, where NetBIOS lookups are sent.
        // Null for an IPv6 entry.
        public IPAddress IPv4BroadcastAddress { get; }

        // All the adapter's IPv6 addresses, for checking the destination of IPv6 packets. They're stored
        // without a zone ID (the %11 in fe80::1%11), so they compare equal to a packet's destination address.
        // Empty for an IPv4 entry.
        public List<IPAddress> IPv6Addresses { get; }

        // The network adapter's physical (MAC) address.
        public PhysicalAddress MacAddress { get; }

        // The network adapter's name in Windows.
        public string Name { get; }

        // The network adapter's description in Windows.
        public string Description { get; }

        public TcpTriggerInterface(IPAddress address, string name, string description, PhysicalAddress macAddress, string guid,
            List<IPAddress> ipv4Addresses = null, IPAddress ipv4BroadcastAddress = null, List<IPAddress> ipv6Addresses = null)
        {
            IP = address;
            IPv4Addresses = ipv4Addresses ?? new List<IPAddress>();
            _ipv4Numbers = IPv4Addresses.Select(IPv4Address.ToNumber).ToArray();
            IPv4BroadcastAddress = ipv4BroadcastAddress;
            IPv6Addresses = ipv6Addresses ?? new List<IPAddress>();
            Name = name;
            Description = description;
            MacAddress = macAddress;
            Guid = guid;
        }

        // Returns true if the address, as a number, is one of the adapter's IPv4 addresses.
        public bool HasIPv4Address(uint address)
        {
            foreach (uint number in _ipv4Numbers)
            {
                if (number == address)
                {
                    return true;
                }
            }
            return false;
        }

        // Returns an entry for the IPv4 addresses of each adapter that's up, excluding loopback and
        // any adapters excluded in the configuration. When IPv6 is monitored, also returns one entry
        // per adapter for its IPv6 addresses.
        public static List<TcpTriggerInterface> GetInterfaces()
        {
            List<TcpTriggerInterface> networkInterfaces = new List<TcpTriggerInterface>();

            // IPv6 is only monitored for TCP, ICMP and name poisoning detection.
            bool isIPv6Monitored = Settings.IsDetectIPv6Enabled
                && (Settings.IsDetectTcpEnabled || Settings.IsDetectIcmpEnabled || Settings.IsDetectNamePoisoningEnabled);

            // Enumerate network interfaces. Determine and record which interfaces to listen on.
            foreach (NetworkInterface networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                // Skip: Adapters excluded by user configuration,
                //       loopback adapters,
                //       and adapters that aren't currently up.
                if (Settings.ExcludedNetworkInterfaces.Contains(networkInterface.Id)
                    || networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback
                    || networkInterface.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                UnicastIPAddressInformationCollection addresses = networkInterface.GetIPProperties().UnicastAddresses;

                // One entry for all the IPv4 addresses.
                if (networkInterface.Supports(NetworkInterfaceComponent.IPv4))
                {
                    TcpTriggerInterface ipv4Interface = GetIPv4Interface(networkInterface, addresses);
                    if (ipv4Interface != null)
                    {
                        networkInterfaces.Add(ipv4Interface);
                    }
                }

                // One entry for all the IPv6 addresses.
                if (isIPv6Monitored && networkInterface.Supports(NetworkInterfaceComponent.IPv6))
                {
                    TcpTriggerInterface ipv6Interface = GetIPv6Interface(networkInterface, addresses);
                    if (ipv6Interface != null)
                    {
                        networkInterfaces.Add(ipv6Interface);
                    }
                }
            }

            return networkInterfaces;
        }

        // Returns one entry for all the adapter's IPv4 addresses, or null if it has none.
        // Its listener binds to the first IPv4 address.
        private static TcpTriggerInterface GetIPv4Interface(NetworkInterface networkInterface, UnicastIPAddressInformationCollection addresses)
        {
            List<IPAddress> ipv4Addresses = new List<IPAddress>();
            IPAddress broadcastAddress = null;
            foreach (UnicastIPAddressInformation address in addresses)
            {
                if (address.Address.AddressFamily == AddressFamily.InterNetwork)
                {
                    if (ipv4Addresses.Count == 0)
                    {
                        broadcastAddress = GetBroadcastAddress(address.Address, address.IPv4Mask);
                    }
                    ipv4Addresses.Add(address.Address);
                }
            }

            if (ipv4Addresses.Count == 0)
            {
                return null;
            }

            return new TcpTriggerInterface(
                address: ipv4Addresses[0],
                name: networkInterface.Name,
                description: networkInterface.Description,
                macAddress: networkInterface.GetPhysicalAddress(),
                guid: networkInterface.Id,
                ipv4Addresses: ipv4Addresses,
                ipv4BroadcastAddress: broadcastAddress);
        }

        // Returns the subnet's broadcast address.
        private static IPAddress GetBroadcastAddress(IPAddress address, IPAddress mask)
        {
            byte[] addressBytes = address.GetAddressBytes();
            byte[] maskBytes = mask.GetAddressBytes();
            byte[] broadcastBytes = new byte[4];
            for (int i = 0; i < 4; i++)
            {
                broadcastBytes[i] = (byte)(addressBytes[i] | ~maskBytes[i]);
            }
            return new IPAddress(broadcastBytes);
        }

        // Returns one entry for all the adapter's IPv6 addresses, or null if it has none. Its listener binds to
        // the link-local address, which IPv6 adapters normally have, or to the first IPv6 address if there isn't one.
        private static TcpTriggerInterface GetIPv6Interface(NetworkInterface networkInterface, UnicastIPAddressInformationCollection addresses)
        {
            IPAddress bindAddress = null;
            List<IPAddress> ipv6Addresses = new List<IPAddress>();

            foreach (UnicastIPAddressInformation address in addresses)
            {
                if (address.Address.AddressFamily != AddressFamily.InterNetworkV6)
                {
                    continue;
                }

                // The bind address keeps its zone ID, which binding to a link-local address needs.
                if (bindAddress == null || (address.Address.IsIPv6LinkLocal && !bindAddress.IsIPv6LinkLocal))
                {
                    bindAddress = address.Address;
                }

                // A copy without the zone ID, for comparing with packets' destination addresses.
                ipv6Addresses.Add(new IPAddress(address.Address.GetAddressBytes()));
            }

            if (bindAddress == null)
            {
                return null;
            }

            return new TcpTriggerInterface(
                address: bindAddress,
                name: networkInterface.Name,
                description: networkInterface.Description,
                macAddress: networkInterface.GetPhysicalAddress(),
                guid: networkInterface.Id,
                ipv6Addresses: ipv6Addresses);
        }
    }
}
