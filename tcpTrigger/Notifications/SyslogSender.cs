using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;

namespace tcpTrigger
{
    // Sends RFC 5424 syslog messages over UDP, TCP, or TLS. Each method throws an exception if the message can't be
    // sent. UDP doesn't report whether the server got the message, so it only fails if the server's address
    // can't be found.
    internal static class SyslogSender
    {
        // Every message is a warning.
        private const int Severity = 4;

        // ISO 8601 with UTC offset, such as 2026-11-27T21:56:03.512-08:00.
        private const string TimeFormat = "yyyy-MM-ddTHH:mm:ss.fffzzz";

        // How long to wait to connect and to send over TCP and TLS.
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
                Connect(client, address, port);
                using (NetworkStream stream = client.GetStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
        }

        // Connects to the server over TLS, sends the message, and closes the connection. The server's certificate
        // must be trusted on this computer, and match the server's name.
        public static void SendTls(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            // Over TLS, each message starts with its length in bytes and a space, so the server can tell where it
            // ends (RFC 5425).
            byte[] body = Encoding.UTF8.GetBytes(BuildMessage(facility, messageId, timestamp, message));
            byte[] length = Encoding.ASCII.GetBytes(body.Length.ToString(CultureInfo.InvariantCulture) + " ");

            string name = server.Trim();
            IPAddress address = GetAddress(name);
            using (TcpClient client = new TcpClient(address.AddressFamily))
            {
                Connect(client, address, port);

                // Keep what's wrong with the certificate, to explain it if the handshake fails.
                SslPolicyErrors certificateErrors = SslPolicyErrors.None;
                X509ChainStatusFlags chainErrors = X509ChainStatusFlags.NoError;
                X509Certificate2 certificate = null;
                bool ValidateCertificate(object sender, X509Certificate serverCertificate, X509Chain chain, SslPolicyErrors errors)
                {
                    certificateErrors = errors;
                    if (chain != null)
                    {
                        foreach (X509ChainStatus status in chain.ChainStatus)
                        {
                            chainErrors |= status.Status;
                        }
                    }
                    if (serverCertificate != null)
                    {
                        certificate = new X509Certificate2(serverCertificate);
                    }
                    return errors == SslPolicyErrors.None;
                }

                using (SslStream stream = new SslStream(client.GetStream(), false, ValidateCertificate))
                {
                    try
                    {
                        stream.AuthenticateAsClient(name);
                    }
                    catch (AuthenticationException) when (certificateErrors != SslPolicyErrors.None)
                    {
                        throw new AuthenticationException(GetCertificateError(name, certificateErrors, chainErrors, certificate));
                    }

                    stream.Write(length, 0, length.Length);
                    stream.Write(body, 0, body.Length);
                }
            }
        }

        // Connects the client to the server, waiting at most TcpTimeoutMilliseconds. Also sets the client's send and
        // receive timeouts, which the TLS handshake uses too.
        private static void Connect(TcpClient client, IPAddress address, int port)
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
            client.ReceiveTimeout = TcpTimeoutMilliseconds;
        }

        // Returns a plain explanation of why the server's certificate wasn't accepted. Each problem is in its
        // own paragraph.
        private static string GetCertificateError(string name, SslPolicyErrors errors, X509ChainStatusFlags chainErrors, X509Certificate2 certificate)
        {
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable) || certificate == null)
            {
                return "The syslog server didn't send a certificate.";
            }

            List<string> problems = new List<string>();
            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
            {
                string certificateName = certificate.GetNameInfo(X509NameType.DnsName, false);
                problems.Add($"The server's certificate is for {certificateName}, not {name}. Enter the name on the certificate as the server address.");
            }

            if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors))
            {
                if (chainErrors.HasFlag(X509ChainStatusFlags.NotTimeValid))
                {
                    problems.Add(DateTime.Now < certificate.NotBefore
                        ? $"The server's certificate isn't valid until {certificate.NotBefore:d}."
                        : $"The server's certificate expired on {certificate.NotAfter:d}.");
                }
                if (chainErrors.HasFlag(X509ChainStatusFlags.UntrustedRoot) || chainErrors.HasFlag(X509ChainStatusFlags.PartialChain))
                {
                    problems.Add("The server's certificate isn't trusted on this computer. Import the certificate, or the CA "
                        + "that issued it, into the computer's Trusted Root Certification Authorities store.");
                }
                if (chainErrors.HasFlag(X509ChainStatusFlags.Revoked))
                {
                    problems.Add("The server's certificate has been revoked.");
                }
                if (problems.Count == 0)
                {
                    problems.Add($"The server's certificate isn't valid: {chainErrors}.");
                }
            }

            return string.Join(Environment.NewLine + Environment.NewLine, problems);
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
