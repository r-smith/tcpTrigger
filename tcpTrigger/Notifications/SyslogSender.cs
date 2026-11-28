using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace tcpTrigger
{
    // Sends RFC 5424 syslog messages over UDP or TCP. Each method throws an exception if the message can't be
    // sent. UDP doesn't report whether the server got the message, so it only fails if the server's address
    // can't be found.
    internal static class SyslogSender
    {
        // Every message is a warning.
        private const int Severity = 4;

        // ISO 8601 with UTC offset, such as 2026-11-27T21:56:03.512-08:00.
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffzzz";

        // How long to wait to connect and to send over TCP.
        private const int TcpTimeoutMilliseconds = 3000;

        // Sends the message in one UDP packet.
        public static void SendUdp(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(BuildMessage(facility, messageId, timestamp, message));
            IPAddress address = GetAddress(server);
            using (UdpClient client = new UdpClient(address.AddressFamily))
            {
                client.Send(bytes, bytes.Length, new IPEndPoint(address, port));
            }
        }

        // Connects to the server, sends the message, and closes the connection.
        public static void SendTcp(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            // Each message ends with a line feed, so the server can tell where it ends (RFC 6587).
            byte[] bytes = Encoding.UTF8.GetBytes(BuildMessage(facility, messageId, timestamp, message) + "\n");
            IPAddress address = GetAddress(server);
            using (TcpClient client = new TcpClient(address.AddressFamily))
            {
                // Connect has no timeout, so wait on ConnectAsync instead.
                Task connect = client.ConnectAsync(address, port);
                try
                {
                    if (!connect.Wait(TcpTimeoutMilliseconds))
                    {
                        throw new TimeoutException(
                            $"The syslog server didn't answer within {TcpTimeoutMilliseconds / 1000} seconds.");
                    }
                }
                catch (AggregateException ex)
                {
                    // Throw the connection error itself, such as a refused connection.
                    throw ex.InnerException;
                }

                client.SendTimeout = TcpTimeoutMilliseconds;
                using (NetworkStream stream = client.GetStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
        }

        // Returns the message as an RFC 5424 syslog line, with the facility's code, such as 16 for local0.
        // messageId tells the kind of message apart, such as "detection" or "test".
        private static string BuildMessage(int facility, string messageId, DateTime timestamp, string message)
        {
            // <PRI>VERSION TIMESTAMP HOSTNAME APP-NAME PROCID MSGID STRUCTURED-DATA MSG
            // There's no process ID or structured data, so those are "-".
            return $"<{facility * 8 + Severity}>1 "
                + timestamp.ToString(TimeFormat, CultureInfo.InvariantCulture)
                + $" {Environment.MachineName} tcpTrigger - {messageId} - {message}";
        }

        // Returns the server's IP address, looking it up in DNS if it's a hostname. Prefers IPv4.
        private static IPAddress GetAddress(string server)
        {
            string name = server.Trim();
            if (IPAddress.TryParse(name, out IPAddress address))
            {
                return address;
            }

            IPAddress[] addresses = Dns.GetHostAddresses(name);
            if (addresses.Length == 0)
            {
                throw new SocketException((int)SocketError.HostNotFound);
            }
            return addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
        }
    }
}
