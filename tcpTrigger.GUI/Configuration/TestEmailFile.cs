using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace tcpTrigger.GUI.Configuration
{
    // A test email for the service to send, for a Microsoft 365 notification that signs in with a certificate. Only
    // the service can read the certificate's private key. Saved as ConfigPaths.TestEmailFileName, which the service
    // reads when it gets the send test email command. Holds no secrets.
    internal sealed class TestEmailFile
    {
        // The most recipients accepted over the pipe. Far more than any real notification.
        private const int MaxRecipients = 1000;

        public string TenantId { get; set; }
        public string ClientId { get; set; }
        public string CertificateThumbprint { get; set; }
        public string FromAddress { get; set; }
        public string FromDisplayName { get; set; }
        public List<string> Recipients { get; set; } = new List<string>();

        // The finished test message, with sample values in place of the variables.
        public string Subject { get; set; }
        public string Body { get; set; }

        // Writes the file next to the configuration, replacing any earlier one.
        public void Save()
        {
            SafeFile.Write(ConfigPaths.TestEmailPath, WriteXml);
        }

        // Writes the file's contents to the stream.
        private void WriteXml(Stream stream)
        {
            using (XmlWriter writer = XmlWriter.Create(stream, new XmlWriterSettings { Indent = true }))
            {
                writer.WriteStartDocument();
                writer.WriteStartElement(ConfigNames.TestEmailRoot);
                ConfigWriter.WriteText(writer, "tenantId", TenantId);
                ConfigWriter.WriteText(writer, "clientId", ClientId);
                ConfigWriter.WriteText(writer, "certificateThumbprint", CertificateThumbprint);
                ConfigWriter.WriteText(writer, "fromAddress", FromAddress);
                ConfigWriter.WriteText(writer, "fromDisplayName", FromDisplayName);
                writer.WriteStartElement("recipientList");
                foreach (string recipient in Recipients)
                {
                    ConfigWriter.WriteText(writer, "address", recipient);
                }
                writer.WriteEndElement();
                ConfigWriter.WriteText(writer, "subject", Subject);
                ConfigWriter.WriteText(writer, "body", Body);
                writer.WriteEndElement();
                writer.WriteEndDocument();
            }
        }

        // Deletes the file, if it's there.
        public static void Delete()
        {
            try
            {
                SafeFile.Delete(ConfigPaths.TestEmailPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // Left behind. The next test replaces it, and the service only reads it when asked to.
            }
        }

        // Sends the test email over the settings helper's pipe.
        public void WriteTo(BinaryWriter writer)
        {
            writer.Write(TenantId ?? string.Empty);
            writer.Write(ClientId ?? string.Empty);
            writer.Write(CertificateThumbprint ?? string.Empty);
            writer.Write(FromAddress ?? string.Empty);
            writer.Write(FromDisplayName ?? string.Empty);
            writer.Write(Recipients.Count);
            foreach (string recipient in Recipients)
            {
                writer.Write(recipient ?? string.Empty);
            }
            writer.Write(Subject ?? string.Empty);
            writer.Write(Body ?? string.Empty);
        }

        // Reads a test email sent with WriteTo.
        public static TestEmailFile ReadFrom(BinaryReader reader)
        {
            TestEmailFile test = new TestEmailFile
            {
                TenantId = reader.ReadString(),
                ClientId = reader.ReadString(),
                CertificateThumbprint = reader.ReadString(),
                FromAddress = reader.ReadString(),
                FromDisplayName = reader.ReadString()
            };
            int count = reader.ReadInt32();
            if (count < 0 || count > MaxRecipients)
            {
                throw new IOException("The test email sent to the helper had too many recipients.");
            }
            for (int i = 0; i < count; i++)
            {
                test.Recipients.Add(reader.ReadString());
            }
            test.Subject = reader.ReadString();
            test.Body = reader.ReadString();
            return test;
        }
    }
}
