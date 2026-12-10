using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using tcpTrigger.GUI.Configuration;

namespace tcpTrigger.GUI.Services
{
    // The GUI's side of the settings helper (see SettingsHelper). Settings starts the helper when it opens, if it needs
    // one, and disposes this when it closes, which ends the helper. Each call blocks until the helper replies, so call
    // them from a background thread. Each throws IOException, with a reason to show, if the request fails.
    internal sealed class SettingsHelperClient : IDisposable
    {
        // How long to wait for the helper to create its pipe after the UAC prompt is approved.
        private const int ConnectTimeoutMilliseconds = 15000;

        private const string StoppedMessage = "The administrator helper for Settings stopped. Close Settings and open it again.";

        private readonly NamedPipeClientStream _pipe;
        private readonly BinaryReader _reader;
        private readonly BinaryWriter _writer;

        private SettingsHelperClient(NamedPipeClientStream pipe)
        {
            _pipe = pipe;
            _reader = new BinaryReader(pipe);
            _writer = new BinaryWriter(pipe);
        }

        // Starts the elevated helper, which shows the UAC prompt, and connects to it. Returns null if the prompt was
        // declined. Throws Win32Exception if the helper couldn't be started, or IOException if it didn't connect.
        public static SettingsHelperClient Start()
        {
            string pipeName = $"tcpTrigger-settings-{Guid.NewGuid():N}";
            int processId;
            using (Process current = Process.GetCurrentProcess())
            {
                processId = current.Id;
            }
            string userSid;
            using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            {
                userSid = identity.User.Value;
            }

            ProcessStartInfo processInfo = new ProcessStartInfo
            {
                Verb = "runas",
                UseShellExecute = true,
                FileName = Assembly.GetExecutingAssembly().Location,
                Arguments = $"{CommandLineArgs.SettingsHelper} {pipeName} {processId} {userSid}"
            };
            try
            {
                using (Process.Start(processInfo))
                {
                }
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ElevatedCommand.ErrorCancelled)
            {
                return null;
            }

            NamedPipeClientStream pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut);
            try
            {
                pipe.Connect(ConnectTimeoutMilliseconds);
            }
            catch (TimeoutException)
            {
                pipe.Dispose();
                throw new IOException("The administrator helper for Settings didn't start in time.");
            }
            return new SettingsHelperClient(pipe);
        }

        // Returns the configuration file's contents, or null if there's no file yet.
        public byte[] LoadConfig()
        {
            return Send(() => _writer.Write(SettingsHelper.LoadRequest), reply =>
            {
                if (reply == SettingsHelper.NotFound)
                {
                    return null;
                }
                int length = _reader.ReadInt32();
                if (length < 0 || length > SettingsHelper.MaxConfigLength)
                {
                    throw new IOException("The settings from the helper were too large.");
                }
                return _reader.ReadBytes(length);
            });
        }

        // Saves the configuration file's contents and has the service reload them. Returns false if the file was saved
        // but the service couldn't apply it.
        public bool SaveConfig(byte[] contents)
        {
            return Send(() =>
            {
                _writer.Write(SettingsHelper.SaveRequest);
                _writer.Write(contents.Length);
                _writer.Write(contents);
            }, reply => reply == SettingsHelper.Succeeded);
        }

        // Starts the service. Returns null if it started, or why it didn't, worded to follow
        // "Unable to start the tcpTrigger service.", the same as ElevatedServiceControl.
        public string StartService()
        {
            try
            {
                Send(() => _writer.Write(SettingsHelper.StartServiceRequest), reply => true);
                return null;
            }
            catch (IOException ex)
            {
                return ex.Message;
            }
        }

        // Stops the service. Returns null if it stopped, or why it didn't, the same as StartService.
        public string StopService()
        {
            try
            {
                Send(() => _writer.Write(SettingsHelper.StopServiceRequest), reply => true);
                return null;
            }
            catch (IOException ex)
            {
                return ex.Message;
            }
        }

        // Has the service send the test email. Returns whether it was sent, and the message to show.
        public (bool Sent, string Message) SendTestEmail(TestEmailFile test)
        {
            return Send(() =>
            {
                _writer.Write(SettingsHelper.SendTestEmailRequest);
                test.WriteTo(_writer);
            }, reply => (reply == SettingsHelper.Succeeded, _reader.ReadString()));
        }

        // Creates a certificate for Microsoft 365 sign-in with `serialNumber`.
        public void CreateCertificate(string name, int years, string serialNumber)
        {
            Send(() =>
            {
                _writer.Write(SettingsHelper.CreateCertificateRequest);
                _writer.Write(name);
                _writer.Write(years);
                _writer.Write(serialNumber);
            }, reply => true);
        }

        // Sends a request and reads the reply. A Failed reply throws IOException with the helper's reason.
        // Any other reply is passed to `readReply`.
        private T Send<T>(Action writeRequest, Func<byte, T> readReply)
        {
            try
            {
                writeRequest();
                _writer.Flush();
                byte reply = _reader.ReadByte();
                if (reply == SettingsHelper.Failed)
                {
                    throw new IOException(_reader.ReadString());
                }
                return readReply(reply);
            }
            catch (Exception ex) when (ex is EndOfStreamException || ex is ObjectDisposedException
                || (ex is IOException && !_pipe.IsConnected))
            {
                throw new IOException(StoppedMessage, ex);
            }
        }

        // Closes the pipe, which ends the helper.
        public void Dispose()
        {
            _pipe.Dispose();
        }
    }
}
