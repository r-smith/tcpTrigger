using System;
using System.Net;
using System.Net.Sockets;

namespace tcpTrigger
{
    // Captures incoming packets on a network interface and queues any detections for their notifications.
    internal class PacketListener
    {
        // The raw socket capturing packets. Created by Start and closed by Stop.
        private Socket _socket;

        // Detections are queued here for their notifications to run.
        private readonly DetectionQueue _detectionQueue;

        // Gets packets that may be answers to a name poisoning lookup. Null when name poisoning detection is off.
        private readonly NamePoisoningDetector _namePoisoningDetector;

        // The network interface this listener captures packets on.
        public TcpTriggerInterface Interface { get; }

        // Set when the listener stops because of an error, so the network check can restart it.
        private volatile bool _hasFailed;
        public bool HasFailed => _hasFailed;

        public PacketListener(TcpTriggerInterface ipInterface, DetectionQueue detectionQueue, NamePoisoningDetector namePoisoningDetector)
        {
            Interface = ipInterface;
            _detectionQueue = detectionQueue;
            _namePoisoningDetector = namePoisoningDetector;
        }

        // Starts capturing packets on the interface. Throws a SocketException if the listener can't start.
        public void Start()
        {
            // IPv6 has its own receive loop.
            if (Interface.IsIPv6)
            {
                StartIPv6();
                return;
            }

            // Buffer for incoming data, reused for every packet.
            byte[] buffer = new byte[512];

            // Bind socket to IP endpoint.
            _socket = new Socket(AddressFamily.InterNetwork, SocketType.Raw, ProtocolType.IP);
            _socket.Bind(new IPEndPoint(Interface.IP, 0));
            _socket.IOControl(IOControlCode.ReceiveAll, BitConverter.GetBytes(1), null);

            // Callback method for processing captured packets.
            void OnReceive(IAsyncResult ar)
            {
                // Complete the receive, as required for every BeginReceive.
                SocketError error;
                int bytesReceived;
                try
                {
                    bytesReceived = _socket.EndReceive(ar, out error);
                }
                catch (ObjectDisposedException)
                {
                    // The listener was stopped. Stop receiving.
                    return;
                }

                // Stop on any error except MessageSize, which only means the packet was larger than the buffer.
                if (error != SocketError.Success && error != SocketError.MessageSize)
                {
                    SetFailed(new SocketException((int)error).Message);
                    return;
                }

                // A packet larger than the buffer fills all of it.
                if (error == SocketError.MessageSize)
                {
                    bytesReceived = buffer.Length;
                }

                // Process the packet. Log any error and keep listening.
                try
                {
                    ProcessPacket(buffer, bytesReceived);
                }
                catch (Exception ex)
                {
                    Logger.WriteError(
                        $"tcpTrigger failed to read a packet on network interface {Interface.Name} ({Interface.IP}). "
                        + "Monitoring continues."
                        + $"{Environment.NewLine}{Environment.NewLine}{ex.GetType().Name}: {ex.Message}",
                        Logger.EventCode.PacketProcessingFailed);
                }

                // Continue listening for new data.
                try
                {
                    _socket.BeginReceive(buffer, 0, buffer.Length, SocketFlags.None, OnReceive, null);
                }
                catch (ObjectDisposedException)
                {
                    // The listener was stopped.
                }
                catch (SocketException ex)
                {
                    SetFailed(ex.Message);
                }
            }

            // Begin listening for data.
            _socket.BeginReceive(buffer, 0, buffer.Length, SocketFlags.None, OnReceive, null);
        }

        // Starts capturing IPv6 packets on the interface. Windows doesn't include the IPv6 header in what it returns,
        // so packets are received with BeginReceiveMessageFrom, which reports their source and destination addresses.
        // Throws a SocketException if the listener can't start.
        private void StartIPv6()
        {
            // Buffer for incoming data, reused for every packet. An IPv6 packet's protocol is found from its checksum,
            // which needs the whole packet. Fragmented packets arrive reassembled, so the buffer holds the largest
            // possible IPv6 payload.
            byte[] buffer = new byte[65535];

            // Bind socket to IP endpoint. Protocol IP (0) is needed: with protocol IPv6 (41) the socket receives nothing.
            _socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Raw, ProtocolType.IP);
            _socket.Bind(new IPEndPoint(Interface.IP, 0));
            _socket.IOControl(IOControlCode.ReceiveAll, BitConverter.GetBytes(1), null);

            // Where each packet's source address is reported. Each receive replaces it with a new endpoint.
            EndPoint source = new IPEndPoint(IPAddress.IPv6Any, 0);

            // Callback method for processing captured packets.
            void OnReceive(IAsyncResult ar)
            {
                // Complete the receive, as required for every BeginReceiveMessageFrom.
                SocketFlags flags = SocketFlags.None;
                IPPacketInformation packetInfo;
                int bytesReceived;
                bool isTruncated;
                try
                {
                    bytesReceived = _socket.EndReceiveMessageFrom(ar, ref flags, ref source, out packetInfo);
                    isTruncated = (flags & SocketFlags.Truncated) != 0;
                }
                catch (ObjectDisposedException)
                {
                    // The listener was stopped. Stop receiving.
                    return;
                }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.MessageSize)
                {
                    // The packet was larger than the buffer.
                    bytesReceived = 0;
                    packetInfo = default;
                    isTruncated = true;
                }
                catch (SocketException ex)
                {
                    SetFailed(ex.Message);
                    return;
                }

                // Process the packet. A packet larger than the buffer is skipped, since its checksum can't be checked.
                // Log any error and keep listening.
                if (!isTruncated)
                {
                    try
                    {
                        ProcessIPv6Packet(buffer, bytesReceived, (IPEndPoint)source, packetInfo.Address);
                    }
                    catch (Exception ex)
                    {
                        Logger.WriteError(
                            $"tcpTrigger failed to read a packet on network interface {Interface.Name} ({Interface.IP}). "
                            + "Monitoring continues."
                            + $"{Environment.NewLine}{Environment.NewLine}{ex.GetType().Name}: {ex.Message}",
                            Logger.EventCode.PacketProcessingFailed);
                    }
                }

                // Continue listening for new data.
                try
                {
                    _socket.BeginReceiveMessageFrom(buffer, 0, buffer.Length, SocketFlags.None, ref source, OnReceive, null);
                }
                catch (ObjectDisposedException)
                {
                    // The listener was stopped.
                }
                catch (SocketException ex)
                {
                    SetFailed(ex.Message);
                }
            }

            // Begin listening for data.
            _socket.BeginReceiveMessageFrom(buffer, 0, buffer.Length, SocketFlags.None, ref source, OnReceive, null);
        }

        // Stops capturing packets on the interface.
        public void Stop()
        {
            _socket?.Close();
        }

        // Marks the listener as failed, so the network check restarts it, and logs the error.
        private void SetFailed(string errorMessage)
        {
            _hasFailed = true;
            Logger.WriteError(
                $"tcpTrigger stopped monitoring network interface {Interface.Name} ({Interface.IP}) because of an error. "
                + "Monitoring will be retried shortly."
                + $"{Environment.NewLine}{Environment.NewLine}{errorMessage}",
                Logger.EventCode.InterfaceMonitoringStopped);
        }

        // Reads the packet header and queues the packet as a detection if it matches a detection rule.
        private void ProcessPacket(byte[] buffer, int length)
        {
            PacketHeader packetHeader = new PacketHeader(buffer, length);

            // Pass possible name poisoning answers to the running lookup: UDP from the NetBIOS or mDNS port, from another
            // computer. This comes before the destination check, since an mDNS answer can be sent to the multicast
            // address. An answer isn't checked against the detection rules, so it isn't also detected as UDP.
            if (_namePoisoningDetector != null
                && _namePoisoningDetector.IsLookupRunning
                && packetHeader.ProtocolType == Protocol.Udp
                && (packetHeader.SourcePort == NamePoisoningLookup.NetbiosPort || packetHeader.SourcePort == NamePoisoningLookup.MdnsPort)
                && !Interface.HasIPv4Address(packetHeader.SourceAddress))
            {
                int dataOffset = (buffer[0] & 0x0F) * 4 + 8;
                IPAddress source = IPv4Address.ToIPAddress(packetHeader.SourceAddress);
                if (_namePoisoningDetector.CheckPacket(packetHeader.SourcePort, buffer, dataOffset, length - dataOffset, source,
                    packetHeader.Ttl, Interface))
                {
                    return;
                }
            }

            // Only check packets sent to one of the interface's addresses. This skips outgoing packets,
            // broadcasts and multicast.
            if (!Interface.HasIPv4Address(packetHeader.DestinationAddress))
            {
                return;
            }

            // Skip this computer's traffic to itself, where the source and destination are the same address.
            if (packetHeader.SourceAddress == packetHeader.DestinationAddress)
            {
                return;
            }

            packetHeader.MatchType = PacketMatcher.GetMatchType(packetHeader);
            if (packetHeader.MatchType == PacketMatch.None)
            {
                return;
            }

            // A detection that matches an ignore rule isn't queued. It's only written to the Ignored event log, and
            // only if that log is enabled.
            IgnoreRule ignoreRule = PacketMatcher.FindIgnoreRule(packetHeader);
            if (ignoreRule != null && !Logger.IsIgnoredLogEnabled)
            {
                return;
            }

            packetHeader.Timestamp = DateTime.Now;
            packetHeader.SourceIP = IPv4Address.ToIPAddress(packetHeader.SourceAddress);
            packetHeader.DestinationIP = IPv4Address.ToIPAddress(packetHeader.DestinationAddress);
            packetHeader.DestinationMac = Interface.MacAddress;

            if (ignoreRule != null)
            {
                NotificationRunner.WriteIgnoredEventLog(packetHeader, ignoreRule);
            }
            else
            {
                // Queue detections for the detection queue thread.
                _detectionQueue.Add(packetHeader);
            }
        }

        // Checks an IPv6 packet's addresses and protocol, and queues it as a detection if it matches a detection rule.
        // The buffer starts at the TCP or ICMPv6 header, since Windows doesn't include the IPv6 header.
        private void ProcessIPv6Packet(byte[] buffer, int length, IPEndPoint source, IPAddress destination)
        {
            if (destination == null)
            {
                return;
            }

            // Remove the source's zone ID (the %11 in fe80::1%11), so it compares with the interface's addresses and
            // the destination, and shows the same way in logs and notifications. Each receive creates a new endpoint,
            // so changing its address doesn't affect anything else.
            IPAddress sourceIP = source.Address;
            sourceIP.ScopeId = 0;

            // Pass possible name poisoning answers to the running lookup: UDP from the mDNS port, from another computer.
            // NetBIOS is IPv4 only, and LLMNR answers go to the lookup's own sockets. This comes before the
            // destination check, since an mDNS answer can be sent to the multicast address. An answer isn't checked
            // against the detection rules.
            if (_namePoisoningDetector != null
                && _namePoisoningDetector.IsLookupRunning
                && length >= 8
                && ((buffer[0] << 8) | buffer[1]) == NamePoisoningLookup.MdnsPort
                && !Interface.IPv6Addresses.Contains(sourceIP)
                && IPv6Checksum.IsValidUdp(buffer, length, sourceIP.GetAddressBytes(), destination.GetAddressBytes())
                && _namePoisoningDetector.CheckPacket(NamePoisoningLookup.MdnsPort, buffer, 8, length - 8, sourceIP, null, Interface))
            {
                return;
            }

            // Only check packets sent to one of the interface's addresses. This skips outgoing packets and
            // multicast, which are most of what's captured. Windows reports the destination without a zone ID,
            // the same as the interface's stored addresses, so they compare equal.
            if (!Interface.IPv6Addresses.Contains(destination))
            {
                return;
            }

            // Skip this computer's traffic to itself, where the source and destination are the same address.
            if (sourceIP.Equals(destination))
            {
                return;
            }

            Protocol protocol = GetIPv6Protocol(buffer, length, sourceIP, destination);
            if (protocol == Protocol.Unknown)
            {
                return;
            }

            PacketHeader packetHeader = new PacketHeader(buffer, protocol, sourceIP, destination);

            packetHeader.MatchType = PacketMatcher.GetMatchTypeIPv6(packetHeader);
            if (packetHeader.MatchType == PacketMatch.None)
            {
                return;
            }

            // A detection that matches an ignore rule isn't queued. It's only written to the Ignored event log, and
            // only if that log is enabled.
            IgnoreRule ignoreRule = PacketMatcher.FindIgnoreRule(packetHeader);
            if (ignoreRule != null && !Logger.IsIgnoredLogEnabled)
            {
                return;
            }

            packetHeader.Timestamp = DateTime.Now;
            packetHeader.DestinationMac = Interface.MacAddress;

            if (ignoreRule != null)
            {
                NotificationRunner.WriteIgnoredEventLog(packetHeader, ignoreRule);
            }
            else
            {
                // Queue detections for the detection queue thread.
                _detectionQueue.Add(packetHeader);
            }
        }

        // Finds whether an IPv6 packet is TCP or ICMPv6 from its checksum. Only a full header is checked:
        // 20 bytes for TCP, and 8 bytes for ICMPv6 (an echo request). Returns Protocol.Unknown for anything else,
        // including UDP. ICMPv6 is returned as Protocol.Icmp, so ICMP detection and ignore rules apply to it.
        private static Protocol GetIPv6Protocol(byte[] buffer, int length, IPAddress source, IPAddress destination)
        {
            byte[] sourceBytes = source.GetAddressBytes();
            byte[] destinationBytes = destination.GetAddressBytes();

            if (length >= 20 && IPv6Checksum.IsValidTcp(buffer, length, sourceBytes, destinationBytes))
            {
                return Protocol.Tcp;
            }
            if (length >= 8 && IPv6Checksum.IsValidIcmpV6(buffer, length, sourceBytes, destinationBytes))
            {
                return Protocol.Icmp;
            }
            return Protocol.Unknown;
        }
    }
}
