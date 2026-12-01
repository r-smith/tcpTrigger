using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace tcpTrigger
{
    // One name poison lookup. Sends the lookup on each network adapter, with the same timing as Windows Server 2022.
    // The packet listeners catch any answers. Once something answers, the remaining sends are skipped.
    internal class NamePoisonLookup : IDisposable
    {
        private const int NetbiosPort = 137;
        private const int MdnsPort = 5353;
        private const int LlmnrPort = 5355;

        // TTLs Windows uses: 128 for the NetBIOS broadcast, 1 for multicast.
        private const byte NetbiosTtl = 128;
        private const byte MulticastTtl = 1;

        // Windows Server 2022 timing, in milliseconds from the start of the lookup.
        private const int LlmnrRetryTime = 410;
        private const int SecondNetbiosTime = 750;
        private const int MdnsRetryTime = 1000;
        private const int ThirdNetbiosTime = 1500;

        // When the lookup ends. Answers are collected until then.
        private const int EndTime = 2250;

        private static readonly IPAddress s_mdnsIPv4 = IPAddress.Parse("224.0.0.251");
        private static readonly IPAddress s_mdnsIPv6 = IPAddress.Parse("ff02::fb");
        private static readonly IPAddress s_llmnrIPv4 = IPAddress.Parse("224.0.0.252");
        private static readonly IPAddress s_llmnrIPv6 = IPAddress.Parse("ff02::1:3");

        // Numbers that carry on from one lookup to the next, like Windows' own. They start at random values.
        // The NetBIOS transaction ID goes up by one each lookup. The IP identification goes up by one each packet.
        private static readonly Random s_random = new Random();
        private static ushort s_netbiosTransactionId = (ushort)s_random.Next(0x10000);
        private static ushort s_netbiosIdentification = (ushort)s_random.Next(0x10000);
        private static ushort s_mdnsIdentification = (ushort)s_random.Next(0x10000);

        // A network adapter to send the lookup on, with its raw sockets while the lookup runs.
        private class Adapter
        {
            public TcpTriggerInterface IPv4;
            public TcpTriggerInterface IPv6; // Null when the adapter's IPv6 addresses aren't monitored.
            public Socket IPv4Socket;
            public Socket IPv6Socket;
            public bool HasFailed;
        }

        private readonly List<Adapter> _adapters = new List<Adapter>();
        private readonly string _name;
        private readonly WaitHandle _stopSignal;
        private readonly ManualResetEvent _answered = new ManualResetEvent(false);
        private Stopwatch _clock;

        // One LLMNR socket for each record type. Like Windows, each sends the IPv4 and IPv6 copies of its lookup
        // from the same port, on every adapter.
        private Socket _llmnrSocketA;
        private Socket _llmnrSocketAaaa;

        // interfaces: the network interfaces being monitored. Each adapter's IPv6 entry, when it has one,
        // is paired with its IPv4 entry. stopSignal is set when the service is stopping.
        public NamePoisonLookup(List<TcpTriggerInterface> interfaces, string name, WaitHandle stopSignal)
        {
            foreach (TcpTriggerInterface entry in interfaces)
            {
                if (!entry.IsIPv6)
                {
                    _adapters.Add(new Adapter
                    {
                        IPv4 = entry,
                        IPv6 = interfaces.Find(other => other.IsIPv6 && other.Guid == entry.Guid)
                    });
                }
            }
            _name = name;
            _stopSignal = stopSignal;
        }

        // Called when something answers the lookup. Skips the remaining sends.
        public void SetAnswered()
        {
            _answered.Set();
        }

        // Sends the lookup, then waits until it ends so answers can be collected.
        // Returns early if the service is stopping.
        public void Run()
        {
            _clock = Stopwatch.StartNew();
            try
            {
                OpenSockets();
                SendLookups();
                WaitUntil(EndTime, stopOnAnswer: false);
            }
            finally
            {
                CloseSockets();
            }
        }

        public void Dispose()
        {
            _answered.Dispose();
        }

        // Sends each part of the lookup at its time. Stops early if something answers or the service is stopping.
        private void SendLookups()
        {
            byte[] netbiosQuery = NamePoisonQuery.BuildNetbios(s_netbiosTransactionId++, _name);
            byte[] mdnsQueryA = NamePoisonQuery.BuildMdns(_name, NamePoisonQuery.RecordTypeA);
            byte[] mdnsQueryAaaa = NamePoisonQuery.BuildMdns(_name, NamePoisonQuery.RecordTypeAaaa);
            byte[] llmnrQueryA = NamePoisonQuery.BuildLlmnr((ushort)s_random.Next(0x10000), _name, NamePoisonQuery.RecordTypeA);
            byte[] llmnrQueryAaaa = NamePoisonQuery.BuildLlmnr((ushort)s_random.Next(0x10000), _name, NamePoisonQuery.RecordTypeAaaa);

            SendToEachAdapter(adapter => SendNetbios(adapter, netbiosQuery));
            SendToEachAdapter(adapter => SendMdns(adapter, mdnsQueryA));
            SendToEachAdapter(adapter => SendMdns(adapter, mdnsQueryAaaa));
            SendToEachAdapter(adapter => SendLlmnr(adapter, _llmnrSocketA, llmnrQueryA));
            SendToEachAdapter(adapter => SendLlmnr(adapter, _llmnrSocketAaaa, llmnrQueryAaaa));

            if (!WaitUntil(LlmnrRetryTime, stopOnAnswer: true))
            {
                return;
            }
            SendToEachAdapter(adapter => SendLlmnr(adapter, _llmnrSocketA, llmnrQueryA));
            SendToEachAdapter(adapter => SendLlmnr(adapter, _llmnrSocketAaaa, llmnrQueryAaaa));

            if (!WaitUntil(SecondNetbiosTime, stopOnAnswer: true))
            {
                return;
            }
            SendToEachAdapter(adapter => SendNetbios(adapter, netbiosQuery));

            if (!WaitUntil(MdnsRetryTime, stopOnAnswer: true))
            {
                return;
            }
            SendToEachAdapter(adapter => SendMdns(adapter, mdnsQueryAaaa));

            if (!WaitUntil(ThirdNetbiosTime, stopOnAnswer: true))
            {
                return;
            }
            SendToEachAdapter(adapter => SendNetbios(adapter, netbiosQuery));
        }

        // Waits until the time, in milliseconds from the start of the lookup. Returns false if the service is stopping,
        // or if stopOnAnswer is true and something has answered.
        private bool WaitUntil(int time, bool stopOnAnswer)
        {
            int remaining = Math.Max(0, time - (int)_clock.ElapsedMilliseconds);
            WaitHandle[] signals = stopOnAnswer
                ? new WaitHandle[] { _stopSignal, _answered }
                : new WaitHandle[] { _stopSignal };
            return WaitHandle.WaitAny(signals, remaining) == WaitHandle.WaitTimeout;
        }

        // Opens the LLMNR sockets, and each adapter's raw sockets. A raw IPv4 socket sends whole packets,
        // IP header included. A raw IPv6 socket sends the UDP header and data, and Windows adds the IPv6 header.
        private void OpenSockets()
        {
            try
            {
                _llmnrSocketA = OpenLlmnrSocket();
                _llmnrSocketAaaa = OpenLlmnrSocket();
            }
            catch (SocketException ex)
            {
                _llmnrSocketA?.Close();
                _llmnrSocketA = null;
                Logger.WriteError(
                    "tcpTrigger failed to open a socket for LLMNR, so this name poison lookup won't include LLMNR."
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.NamePoisonLookupFailed);
            }

            SendToEachAdapter(adapter =>
            {
                adapter.IPv4Socket = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.Udp);
                adapter.IPv4Socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.HeaderIncluded, true);
                adapter.IPv4Socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.Broadcast, true);
                adapter.IPv4Socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface,
                    adapter.IPv4.IP.GetAddressBytes());
                adapter.IPv4Socket.Bind(new IPEndPoint(adapter.IPv4.IP, 0));

                if (adapter.IPv6 != null)
                {
                    adapter.IPv6Socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Raw, ProtocolType.Udp);
                    adapter.IPv6Socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastInterface,
                        (int)adapter.IPv6.IP.ScopeId);
                    adapter.IPv6Socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastTimeToLive, (int)MulticastTtl);
                    adapter.IPv6Socket.Bind(new IPEndPoint(adapter.IPv6.IP, 0));
                }
            });
        }

        // A socket for both IPv4 and IPv6, on a port Windows picks. Multicast packets already go out with
        // TTL and hop limit 1, the same as Windows' LLMNR lookups.
        private static Socket OpenLlmnrSocket()
        {
            Socket socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp)
            {
                DualMode = true
            };
            socket.Bind(new IPEndPoint(IPAddress.IPv6Any, 0));
            return socket;
        }

        private void CloseSockets()
        {
            _llmnrSocketA?.Close();
            _llmnrSocketAaaa?.Close();
            foreach (Adapter adapter in _adapters)
            {
                adapter.IPv4Socket?.Close();
                adapter.IPv6Socket?.Close();
            }
        }

        // Runs the send on each adapter. If it fails on an adapter, logs the error and skips that adapter
        // for the rest of the lookup.
        private void SendToEachAdapter(Action<Adapter> send)
        {
            foreach (Adapter adapter in _adapters)
            {
                if (adapter.HasFailed)
                {
                    continue;
                }

                try
                {
                    send(adapter);
                }
                catch (SocketException ex)
                {
                    adapter.HasFailed = true;
                    Logger.WriteError(
                        $"tcpTrigger failed to send a name poison lookup on network interface {adapter.IPv4.Name} ({adapter.IPv4.IP})."
                        + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                        Logger.EventCode.NamePoisonLookupFailed);
                }
            }
        }

        // Sends the NetBIOS lookup from port 137 to the subnet's broadcast address.
        private void SendNetbios(Adapter adapter, byte[] query)
        {
            IPAddress broadcast = adapter.IPv4.IPv4BroadcastAddress;
            byte[] packet = RawUdpPacket.BuildIPv4(adapter.IPv4.IP, broadcast, NetbiosTtl, s_netbiosIdentification++,
                NetbiosPort, NetbiosPort, query);
            adapter.IPv4Socket.SendTo(packet, new IPEndPoint(broadcast, 0));
        }

        // Sends the mDNS lookup from port 5353 over IPv4, then over IPv6 when the adapter's IPv6 addresses are monitored.
        private void SendMdns(Adapter adapter, byte[] query)
        {
            byte[] packet = RawUdpPacket.BuildIPv4(adapter.IPv4.IP, s_mdnsIPv4, MulticastTtl, s_mdnsIdentification++,
                MdnsPort, MdnsPort, query);
            adapter.IPv4Socket.SendTo(packet, new IPEndPoint(s_mdnsIPv4, 0));

            if (adapter.IPv6Socket != null)
            {
                IPAddress destination = new IPAddress(s_mdnsIPv6.GetAddressBytes(), adapter.IPv6.IP.ScopeId);
                byte[] udp = RawUdpPacket.BuildIPv6(adapter.IPv6.IP, destination, MdnsPort, MdnsPort, query);
                adapter.IPv6Socket.SendTo(udp, new IPEndPoint(destination, 0));
            }
        }

        // Sends the LLMNR lookup over IPv6 when the adapter's IPv6 addresses are monitored, then over IPv4.
        // The socket is pointed at the adapter before each send. Does nothing if the socket couldn't be opened.
        private void SendLlmnr(Adapter adapter, Socket socket, byte[] query)
        {
            if (socket == null)
            {
                return;
            }

            if (adapter.IPv6 != null)
            {
                IPAddress destination = new IPAddress(s_llmnrIPv6.GetAddressBytes(), adapter.IPv6.IP.ScopeId);
                socket.SetSocketOption(SocketOptionLevel.IPv6, SocketOptionName.MulticastInterface, (int)adapter.IPv6.IP.ScopeId);
                socket.SendTo(query, new IPEndPoint(destination, LlmnrPort));
            }

            socket.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, adapter.IPv4.IP.GetAddressBytes());
            socket.SendTo(query, new IPEndPoint(s_llmnrIPv4, LlmnrPort));
        }
    }
}
