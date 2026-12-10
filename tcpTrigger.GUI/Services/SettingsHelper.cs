using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using tcpTrigger.GUI.Configuration;

namespace tcpTrigger.GUI.Services
{
    // The elevated side of Settings. When the GUI can't change the configuration file itself, Settings starts an
    // elevated copy of this application with CommandLineArgs.SettingsHelper, which takes one UAC prompt. Settings then
    // loads, saves, starts and stops the service, sends certificate test emails, and creates certificates through it
    // until Settings closes.
    // The two talk over a named pipe that only the GUI process can use. SettingsHelperClient is the GUI's side.
    internal static class SettingsHelper
    {
        // Requests, each one byte. Save is followed by the configuration file's contents: their length, then the bytes.
        // SendTestEmail is followed by the test email (TestEmailFile.WriteTo). CreateCertificate is followed by the
        // certificate's name, years, and serial number.
        public const byte LoadRequest = 1;
        public const byte SaveRequest = 2;
        public const byte StartServiceRequest = 3;
        public const byte StopServiceRequest = 4;
        public const byte SendTestEmailRequest = 5;
        public const byte CreateCertificateRequest = 6;

        // Replies, each one byte. A successful load is followed by the file's contents, and a failure by its reason.
        public const byte Succeeded = 0;
        public const byte NotFound = 1;      // Load: there's no configuration file yet.
        public const byte Failed = 2;
        public const byte ReloadFailed = 3;  // Save: saved, but the service couldn't apply it.
        public const byte TestEmailFailed = 4;  // SendTestEmail: not sent. Followed by the message to show, as is a success.

        // The largest configuration file accepted. Far larger than any real one.
        public const int MaxConfigLength = 16 * 1024 * 1024;

        // How long to wait for the GUI to connect.
        private const int ConnectTimeoutMilliseconds = 15000;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetNamedPipeClientProcessId(IntPtr pipe, out uint clientProcessId);

        // Runs in the elevated copy. Creates the pipe, which only `userSid` can open, and serves the GUI process
        // `guiProcessId` until it disconnects. Any other process that connects is turned away.
        public static int Run(string pipeName, int guiProcessId, string userSid)
        {
            PipeSecurity security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(userSid), PipeAccessRights.ReadWrite, AccessControlType.Allow));

            using (NamedPipeServerStream pipe = new NamedPipeServerStream(
                pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security))
            {
                IAsyncResult connecting = pipe.BeginWaitForConnection(null, null);
                if (!connecting.AsyncWaitHandle.WaitOne(ConnectTimeoutMilliseconds))
                {
                    return CommandLineArgs.ExitFailure;
                }
                pipe.EndWaitForConnection(connecting);

                if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(), out uint clientProcessId)
                    || clientProcessId != guiProcessId)
                {
                    return CommandLineArgs.ExitFailure;
                }

                using (BinaryReader reader = new BinaryReader(pipe))
                using (BinaryWriter writer = new BinaryWriter(pipe))
                {
                    // Serve requests until the GUI closes the pipe, which it does when Settings closes or the GUI exits.
                    try
                    {
                        while (true)
                        {
                            switch (reader.ReadByte())
                            {
                                case LoadRequest:
                                    Load(writer);
                                    break;
                                case SaveRequest:
                                    Save(reader, writer);
                                    break;
                                case StartServiceRequest:
                                    StartService(writer);
                                    break;
                                case StopServiceRequest:
                                    StopService(writer);
                                    break;
                                case SendTestEmailRequest:
                                    SendTestEmail(reader, writer);
                                    break;
                                case CreateCertificateRequest:
                                    CreateCertificate(reader, writer);
                                    break;
                                default:
                                    return CommandLineArgs.ExitUnknownCommand;
                            }
                            writer.Flush();
                        }
                    }
                    catch (Exception ex) when (ex is EndOfStreamException || ex is IOException)
                    {
                        return CommandLineArgs.ExitSuccess;
                    }
                }
            }
        }

        // Replies with the configuration file's contents, or NotFound if there's no file yet.
        private static void Load(BinaryWriter writer)
        {
            string path = ConfigPaths.GetLoadPath();
            byte[] contents;
            try
            {
                if (!File.Exists(path))
                {
                    writer.Write(NotFound);
                    return;
                }
                contents = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                WriteFailed(writer, ex.Message);
                return;
            }

            writer.Write(Succeeded);
            writer.Write(contents.Length);
            writer.Write(contents);
        }

        // Reads the configuration the GUI sent and saves it, then tells the service to reload it. Reading it first
        // means only a valid tcpTrigger configuration can be written, and the destination never comes from the GUI.
        private static void Save(BinaryReader reader, BinaryWriter writer)
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > MaxConfigLength)
            {
                WriteFailed(writer, "The settings sent to the helper were too large.");
                return;
            }
            byte[] contents = reader.ReadBytes(length);

            try
            {
                ServiceConfig config;
                string path = ConfigPaths.GetConfigPath();
                using (MemoryStream stream = new MemoryStream(contents))
                {
                    config = ConfigReader.Load(stream, path);
                }
                ConfigWriter.Save(config, path);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                WriteFailed(writer, ex.Message);
                return;
            }

            writer.Write(TcpTriggerService.Reload() ? Succeeded : ReloadFailed);
        }

        private static void StartService(BinaryWriter writer)
        {
            if (TcpTriggerService.Start())
            {
                writer.Write(Succeeded);
            }
            else
            {
                WriteFailed(writer, "Check the Windows event log for details.");
            }
        }

        private static void StopService(BinaryWriter writer)
        {
            if (TcpTriggerService.Stop())
            {
                writer.Write(Succeeded);
            }
            else
            {
                WriteFailed(writer, "Check the Windows event log for details.");
            }
        }

        // Has the service send the test email the GUI sent, then replies with the result and the message to show.
        // The file always goes next to the configuration, so its destination never comes from the GUI.
        private static void SendTestEmail(BinaryReader reader, BinaryWriter writer)
        {
            TestEmailFile test;
            try
            {
                test = TestEmailFile.ReadFrom(reader);
            }
            catch (IOException ex) when (!(ex is EndOfStreamException))
            {
                WriteFailed(writer, ex.Message);
                return;
            }

            (bool Sent, string Message) result = TcpTriggerService.SendTestEmail(test);
            writer.Write(result.Sent ? Succeeded : TestEmailFailed);
            writer.Write(result.Message ?? string.Empty);
        }

        // Creates the certificate the GUI asked for, after checking that the request is one the GUI would make.
        private static void CreateCertificate(BinaryReader reader, BinaryWriter writer)
        {
            string name = reader.ReadString();
            int years = reader.ReadInt32();
            string serialNumber = reader.ReadString();
            if (!CertificateCreator.IsValidRequest(name, years, serialNumber))
            {
                WriteFailed(writer, "The certificate request sent to the helper wasn't valid.");
                return;
            }

            try
            {
                CertificateCreator.Create(name, years, serialNumber);
            }
            catch (Exception ex)
            {
                WriteFailed(writer, ex.Message);
                return;
            }
            writer.Write(Succeeded);
        }

        private static void WriteFailed(BinaryWriter writer, string reason)
        {
            writer.Write(Failed);
            writer.Write(reason);
        }
    }
}
