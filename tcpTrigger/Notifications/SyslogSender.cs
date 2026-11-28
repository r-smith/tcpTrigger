using System;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace tcpTrigger
{
    // Sends RFC 5424 syslog messages over UDP. Throws an exception if the server's address can't be found.
    // UDP doesn't report whether the server got the message.
    internal static class SyslogSender
    {
        // Every message is a warning.
        private const int Severity = 4;

        // ISO 8601 with UTC offset, such as 2026-11-27T21:56:03.512-08:00.
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffzzz";

        // Sends the message with the facility's code, such as 16 for local0. messageId tells the kind of
        // message apart, such as "detection" or "test".
        public static void Send(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            // <PRI>VERSION TIMESTAMP HOSTNAME APP-NAME PROCID MSGID STRUCTURED-DATA MSG
            // There's no process ID or structured data, so those are "-".
            string line = $"<{facility * 8 + Severity}>1 "
                + timestamp.ToString(TimeFormat, CultureInfo.InvariantCulture)
                + $" {Environment.MachineName} tcpTrigger - {messageId} - {message}";

            byte[] bytes = Encoding.UTF8.GetBytes(line);
            IPAddress address = GetAddress(server);
            using (UdpClient client = new UdpClient(address.AddressFamily))
            {
                client.Send(bytes, bytes.Length, new IPEndPoint(address, port));
            }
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
