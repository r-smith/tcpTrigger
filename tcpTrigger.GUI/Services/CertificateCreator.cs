using System;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;

namespace tcpTrigger.GUI.Services
{
    // Creates a self-signed certificate for Microsoft 365 sign-in, in Local Computer > Personal. Its private key can't
    // be exported, and the tcpTrigger service can read it. Needs administrator rights.
    internal static class CertificateCreator
    {
        // Microsoft 365 sign-in only accepts RSA keys, of at least 2048 bits.
        private const int KeySize = 3072;

        // The CNG property that holds a key's security descriptor, and the flag that selects its DACL.
        private const string SecurityDescriptorProperty = "Security Descr";
        private const CngPropertyOptions DaclSecurityInformation = (CngPropertyOptions)4;

        // Read access to a key, as Manage Private Keys in certlm.msc grants it.
        private const int GenericRead = unchecked((int)0x80000000);

        // The client authentication extended key usage.
        private const string ClientAuthenticationOid = "1.3.6.1.5.5.7.3.2";

        // NT SERVICE\tcpTrigger. A service SID comes from the service's name, so it's the same on every computer.
        private static readonly SecurityIdentifier s_serviceSid =
            new SecurityIdentifier("S-1-5-80-3722425076-1336804427-3633435087-2032177327-4273967854");

        // The name to suggest: tcpTrigger and this computer's name, to tell apart certificates from several computers.
        public static string DefaultName => "tcpTrigger " + Environment.MachineName;

        // Creates the certificate, valid for `years`, and returns it without its private key: the .cer to upload to
        // the app registration. If any step fails, the key is deleted, so nothing is left behind.
        public static byte[] Create(string name, int years)
        {
            CngKeyCreationParameters parameters = new CngKeyCreationParameters
            {
                Provider = CngProvider.MicrosoftSoftwareKeyStorageProvider,
                KeyCreationOptions = CngKeyCreationOptions.MachineKey,
                ExportPolicy = CngExportPolicies.None,
                KeyUsage = CngKeyUsages.Signing
            };
            parameters.Parameters.Add(
                new CngProperty("Length", BitConverter.GetBytes(KeySize), CngPropertyOptions.None));

            CngKey key = CngKey.Create(CngAlgorithm.Rsa, "tcpTrigger-" + Guid.NewGuid().ToString("N"), parameters);
            try
            {
                GrantServiceRead(key);
                using (RSACng rsa = new RSACng(key))
                {
                    CertificateRequest request = new CertificateRequest(
                        BuildSubject(name), rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    OidCollection enhancedKeyUsages = new OidCollection { new Oid(ClientAuthenticationOid) };
                    request.CertificateExtensions.Add(
                        new X509BasicConstraintsExtension(false, false, 0, false));
                    request.CertificateExtensions.Add(
                        new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
                    request.CertificateExtensions.Add(
                        new X509EnhancedKeyUsageExtension(enhancedKeyUsages, false));
                    request.CertificateExtensions.Add(
                        new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

                    // Starts a few minutes back, in case Microsoft's clock is slightly behind this computer's.
                    DateTimeOffset now = DateTimeOffset.UtcNow;
                    using (X509Certificate2 certificate =
                        request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(years)))
                    {
                        using (X509Store store = new X509Store(StoreName.My, StoreLocation.LocalMachine))
                        {
                            store.Open(OpenFlags.ReadWrite);
                            store.Add(certificate);
                        }
                        return certificate.Export(X509ContentType.Cert);
                    }
                }
            }
            catch
            {
                key.Delete();
                throw;
            }
            finally
            {
                key.Dispose();
            }
        }

        // Gives the tcpTrigger service Read access to the key, keeping the access it already has.
        private static void GrantServiceRead(CngKey key)
        {
            CngProperty property = key.GetProperty(SecurityDescriptorProperty, DaclSecurityInformation);
            CommonSecurityDescriptor descriptor = new CommonSecurityDescriptor(false, false, property.GetValue(), 0);
            descriptor.DiscretionaryAcl.AddAccess(
                AccessControlType.Allow, s_serviceSid, GenericRead, InheritanceFlags.None, PropagationFlags.None);

            byte[] bytes = new byte[descriptor.BinaryLength];
            descriptor.GetBinaryForm(bytes, 0);
            key.SetProperty(new CngProperty(SecurityDescriptorProperty, bytes, DaclSecurityInformation));
        }

        // Returns CN=name. The name is quoted, with any quotes in it doubled, so commas and other special characters
        // are part of the name.
        private static X500DistinguishedName BuildSubject(string name)
        {
            return new X500DistinguishedName("CN=\"" + name.Replace("\"", "\"\"") + "\"");
        }
    }
}
