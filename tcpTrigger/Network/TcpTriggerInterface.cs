using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace tcpTrigger
{
    // Compares interfaces by IP and MAC address, to detect network changes.
    // An IPv6 entry is compared by the address its listener binds to, not all its IPv6 addresses, so Windows
    // replacing a temporary IPv6 address isn't logged as a network change. Any address change still restarts
    // the listeners, which picks up the new addresses.
    internal class TcpTriggerInterfaceComparer : IEqualityComparer<TcpTriggerInterface>
    {
        public bool Equals(TcpTriggerInterface x, TcpTriggerInterface y)
        {
            return x.IP.Equals(y.IP) && x.MacAddress.Equals(y.MacAddress);
        }

        public int GetHashCode(TcpTriggerInterface obj)
        {
            return obj.IP.GetHashCode();
        }
    }

    // A network interface address that tcpTrigger can monitor.
    // An adapter with several IPv4 addresses has one of these per address, plus one for all its IPv6 addresses.
    internal class TcpTriggerInterface
    {
        // The network adapter's ID, as reported by Windows.
        public string Guid { get; }

        // The network adapter's IP address. For an IPv6 entry, the address its listener binds to.
        public IPAddress IP { get; }

        // True for an IPv6 entry.
        public bool IsIPv6 => IP.AddressFamily == AddressFamily.InterNetworkV6;

        // The IP address as a number, for comparing with packets. IPv4 only.
        public uint Address { get; }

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
            List<IPAddress> ipv6Addresses = null)
        {
            IP = address;
            Address = IsIPv6 ? 0 : IPv4Address.ToNumber(address);
            IPv6Addresses = ipv6Addresses ?? new List<IPAddress>();
            Name = name;
            Description = description;
            MacAddress = macAddress;
            Guid = guid;
        }

        // Returns an entry for each IPv4 address on adapters that are up, excluding loopback and
        // any adapters excluded in the configuration. When IPv6 is monitored, also returns one entry
        // per adapter for its IPv6 addresses.
        public static List<TcpTriggerInterface> GetInterfaces()
        {
            List<TcpTriggerInterface> networkInterfaces = new List<TcpTriggerInterface>();

            // IPv6 is only monitored for ICMP and TCP detection.
            bool isIPv6Monitored = Settings.IsDetectIPv6Enabled
                && (Settings.IsDetectIcmpEnabled || Settings.IsDetectTcpEnabled);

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

                // One entry per IPv4 address.
                if (networkInterface.Supports(NetworkInterfaceComponent.IPv4))
                {
                    foreach (UnicastIPAddressInformation address in addresses)
                    {
                        if (address.Address.AddressFamily != AddressFamily.InterNetwork)
                        {
                            continue;
                        }

                        networkInterfaces.Add(
                            new TcpTriggerInterface(
                                address: address.Address,
                                name: networkInterface.Name,
                                description: networkInterface.Description,
                                macAddress: networkInterface.GetPhysicalAddress(),
                                guid: networkInterface.Id)
                            );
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
