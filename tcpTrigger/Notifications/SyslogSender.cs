using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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

        // Sends the message in one UDP packet.
        public static void SendUdp(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            using (SyslogConnection connection = SyslogConnection.OpenUdp(server, port))
            {
                connection.Send(facility, messageId, timestamp, message);
            }
        }

        // Connects to the server, sends the message, and closes the connection.
        public static void SendTcp(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            using (SyslogConnection connection = SyslogConnection.Open(server, port, useTls: false))
            {
                connection.Send(facility, messageId, timestamp, message);
            }
        }

        // Connects to the server over TLS, sends the message, and closes the connection. The server's certificate
        // must be trusted on this computer, and match the server's name.
        public static void SendTls(string server, int port, int facility, string messageId, DateTime timestamp, string message)
        {
            using (SyslogConnection connection = SyslogConnection.Open(server, port, useTls: true))
            {
                connection.Send(facility, messageId, timestamp, message);
            }
        }

        // Returns the message as an RFC 5424 syslog line, with the facility's code, such as 16 for local0.
        // messageId tells the kind of message apart, such as "detection" or "test".
        internal static string BuildMessage(int facility, string messageId, DateTime timestamp, string message)
        {
            // <PRI>VERSION TIMESTAMP HOSTNAME APP-NAME PROCID MSGID STRUCTURED-DATA MSG
            // There's no process ID or structured data, so those are "-".
            return $"<{facility * 8 + Severity}>1 "
                + timestamp.ToString(TimeFormat, CultureInfo.InvariantCulture)
                + $" {Environment.MachineName} tcpTrigger - {messageId} - {message}";
        }

        // Returns the server's IP address, looking it up in DNS if it's a hostname. Prefers IPv4.
        internal static IPAddress GetAddress(string server)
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

    // A TCP, TLS, or UDP connection to a syslog server, for sending one or more messages. Each method throws an
    // exception if it fails. UDP doesn't connect: it's a socket kept for sending to the server's address, which is
    // looked up once.
    internal sealed class SyslogConnection : IDisposable
    {
        // How long to wait to connect, to finish the TLS handshake, and to send over TCP and TLS.
        private const int TcpTimeoutMilliseconds = 3000;

        // How long to wait, in all, for the server to close its end of a TCP or TLS connection.
        private const int CloseTimeoutMilliseconds = 1000;

        // For TCP and TLS. Null for UDP.
        private readonly TcpClient _tcpClient;
        private readonly Stream _stream;
        private readonly bool _isTls;

        // For UDP. Null for TCP and TLS.
        private readonly UdpClient _udpClient;
        private readonly IPEndPoint _udpEndPoint;

        private SyslogConnection(TcpClient tcpClient, Stream stream, bool isTls)
        {
            _tcpClient = tcpClient;
            _stream = stream;
            _isTls = isTls;
        }

        private SyslogConnection(UdpClient udpClient, IPEndPoint udpEndPoint)
        {
            _udpClient = udpClient;
            _udpEndPoint = udpEndPoint;
        }

        // Connects to the server. With useTls, also completes the TLS handshake. The server's certificate must be
        // trusted on this computer, and match the server's name.
        public static SyslogConnection Open(string server, int port, bool useTls)
        {
            string name = server.Trim();
            IPAddress address = SyslogSender.GetAddress(name);
            TcpClient client = new TcpClient(address.AddressFamily);
            try
            {
                Connect(client, address, port);
                Stream stream = useTls ? (Stream)Authenticate(client, name) : client.GetStream();
                return new SyslogConnection(client, stream, useTls);
            }
            catch
            {
                client.Close();
                throw;
            }
        }

        // Looks up the server's address and creates a UDP socket for sending to it.
        public static SyslogConnection OpenUdp(string server, int port)
        {
            IPAddress address = SyslogSender.GetAddress(server);
            return new SyslogConnection(new UdpClient(address.AddressFamily), new IPEndPoint(address, port));
        }

        // True if the server has closed the TCP or TLS connection. Syslog servers don't send anything back, so
        // anything to read means the server is closing it. Always false for UDP.
        public bool IsClosedByServer
        {
            get
            {
                if (_tcpClient == null)
                {
                    return false;
                }

                try
                {
                    return _tcpClient.Client.Poll(0, SelectMode.SelectRead);
                }
                catch (SocketException)
                {
                    return true;
                }
            }
        }

        // Sends the message. Over UDP, each message is one packet. Over TCP, each message ends with a line feed
        // (RFC 6587). Over TLS, each message starts with its length in bytes and a space (RFC 5425). Either way, the
        // server can tell where each message ends.
        public void Send(int facility, string messageId, DateTime timestamp, string message)
        {
            string text = SyslogSender.BuildMessage(facility, messageId, timestamp, message);
            if (_udpClient != null)
            {
                byte[] packet = Encoding.UTF8.GetBytes(text);
                _udpClient.Send(packet, packet.Length, _udpEndPoint);
                return;
            }

            byte[] bytes;
            if (_isTls)
            {
                byte[] body = Encoding.UTF8.GetBytes(text);
                byte[] length = Encoding.ASCII.GetBytes(body.Length.ToString(CultureInfo.InvariantCulture) + " ");
                bytes = new byte[length.Length + body.Length];
                length.CopyTo(bytes, 0);
                body.CopyTo(bytes, length.Length);
            }
            else
            {
                bytes = Encoding.UTF8.GetBytes(text + "\n");
            }
            _stream.Write(bytes, 0, bytes.Length);
        }

        public void Dispose()
        {
            if (_tcpClient != null)
            {
                CloseGracefully();
            }
            _stream?.Dispose();
            _tcpClient?.Close();
            _udpClient?.Close();
        }

        // Tells the server the connection is ending, so it reads every message before closing. Over TLS, sends TLS's
        // close message first. Then reads and discards what the server sent, such as a TLS session ticket, until the
        // server closes its end. Closing with unread data resets the connection, and a reset can make the server lose
        // messages it hasn't read yet.
        private void CloseGracefully()
        {
            Socket socket = _tcpClient.Client;

            // Each step has its own try, so a failed TLS close message doesn't skip ending the connection normally.
            if (_stream is SslStream sslStream)
            {
                try
                {
                    sslStream.ShutdownAsync().Wait(TcpTimeoutMilliseconds);
                }
                catch
                {
                    // TLS's close message couldn't be sent. The connection still ends normally below.
                }
            }

            try
            {
                socket.Shutdown(SocketShutdown.Send);
            }
            catch
            {
                // The connection is already broken. Dispose closes it.
                return;
            }

            try
            {
                // Stops after CloseTimeoutMilliseconds in all, so a server that keeps sending can't hold it here.
                socket.ReceiveTimeout = CloseTimeoutMilliseconds;
                byte[] buffer = new byte[4096];
                Stopwatch elapsed = Stopwatch.StartNew();
                while (elapsed.ElapsedMilliseconds < CloseTimeoutMilliseconds && socket.Receive(buffer) > 0)
                {
                    // Discard it.
                }
            }
            catch
            {
                // The server didn't close its end in time, or the connection broke. Dispose closes it either way.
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

        // Completes the TLS handshake and returns the stream to send over. If the server's certificate isn't
        // accepted, the exception explains why.
        private static SslStream Authenticate(TcpClient client, string name)
        {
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

            SslStream stream = new SslStream(client.GetStream(), false, ValidateCertificate);
            try
            {
                // The client's timeouts only limit each read, so a server that sends slowly could make the handshake
                // last forever. Wait on AuthenticateAsClientAsync instead, so the whole handshake has a time limit.
                Task handshake = stream.AuthenticateAsClientAsync(name);
                try
                {
                    if (!handshake.Wait(TcpTimeoutMilliseconds))
                    {
                        throw new TimeoutException(
                            $"The syslog server didn't finish the TLS handshake within {TcpTimeoutMilliseconds / 1000} seconds.");
                    }
                }
                catch (AggregateException ex)
                {
                    // Throw the handshake error itself, such as a certificate that isn't accepted.
                    throw ex.InnerException;
                }
                return stream;
            }
            catch (AuthenticationException) when (certificateErrors != SslPolicyErrors.None)
            {
                stream.Dispose();
                throw new AuthenticationException(GetCertificateError(name, certificateErrors, chainErrors, certificate));
            }
            catch
            {
                stream.Dispose();
                throw;
            }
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
    }
}
