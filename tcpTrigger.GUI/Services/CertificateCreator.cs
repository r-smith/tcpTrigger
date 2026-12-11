using System;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;

namespace tcpTrigger.GUI.Services
{
    // Creates a self-signed certificate for Microsoft 365 sign-in, in Local Computer > Personal. Its private key can't
    // be exported, and the tcpTrigger service can read it. Creating needs administrator rights, so the GUI runs it
    // through the settings helper, directly if it's elevated, or in an elevated copy
    // (CommandLineArgs.CreateCertificate). The GUI picks the certificate's serial number, then finds the new
    // certificate in the store by it.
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

        // The validity periods the GUI offers, in years.
        public static readonly int[] ValidYears = { 1, 2, 3, 5, 7 };

        // Returns a new random serial number, as hex. Its first byte is 01 to 7F, so the certificate stores it exactly
        // as written: positive, as serial numbers must be, with no leading zero to drop.
        public static string NewSerialNumber()
        {
            byte[] serialNumber = new byte[16];
            using (RandomNumberGenerator random = RandomNumberGenerator.Create())
            {
                random.GetBytes(serialNumber);
            }
            serialNumber[0] = (byte)((serialNumber[0] & 0x7F) | 0x01);
            return BitConverter.ToString(serialNumber).Replace("-", string.Empty);
        }

        // True if the request is one the GUI would make. The settings helper and the elevated copy check this, since
        // the request comes from the unelevated GUI.
        public static bool IsValidRequest(string name, int years, string serialNumber)
        {
            return !string.IsNullOrWhiteSpace(name)
                && name.Length <= 200
                && Array.IndexOf(ValidYears, years) >= 0
                && serialNumber != null
                && serialNumber.Length == 32
                && Array.TrueForAll(serialNumber.ToCharArray(), Uri.IsHexDigit);
        }

        // Creates the certificate, valid for `years`, with `serialNumber` (hex). If any step fails, the key is deleted,
        // so nothing is left behind.
        public static void Create(string name, int years, string serialNumber)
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
                    X509SignatureGenerator signer = X509SignatureGenerator.CreateForRSA(rsa, RSASignaturePadding.Pkcs1);
                    using (X509Certificate2 publicOnly = request.Create(
                        request.SubjectName, signer, now.AddMinutes(-5), now.AddYears(years), HexToBytes(serialNumber)))
                    using (X509Certificate2 certificate = publicOnly.CopyWithPrivateKey(rsa))
                    using (X509Store store = new X509Store(StoreName.My, StoreLocation.LocalMachine))
                    {
                        store.Open(OpenFlags.ReadWrite);
                        store.Add(certificate);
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

        // Returns the certificate created with `serialNumber`, from Local Computer > Personal. Reading it there doesn't
        // need administrator rights. Throws InvalidOperationException if it isn't there.
        public static X509Certificate2 FindBySerialNumber(string serialNumber)
        {
            using (X509Store store = new X509Store(StoreName.My, StoreLocation.LocalMachine))
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                X509Certificate2Collection found =
                    store.Certificates.Find(X509FindType.FindBySerialNumber, serialNumber, false);
                if (found.Count == 0)
                {
                    throw new InvalidOperationException(
                        "The new certificate wasn't found in Local Computer > Personal.");
                }
                return found[0];
            }
        }

        // Returns the arguments for an elevated copy that creates the certificate. The name is base64-encoded, so
        // spaces and quotes in it survive the command line.
        public static string BuildArguments(string name, int years, string serialNumber)
        {
            string encodedName = Convert.ToBase64String(Encoding.UTF8.GetBytes(name));
            return $"{CommandLineArgs.CreateCertificate} {encodedName} {years} {serialNumber}";
        }

        // Runs in the elevated copy, with the arguments after CommandLineArgs.CreateCertificate. Returns an exit code.
        public static int RunElevated(string encodedName, string yearsText, string serialNumber)
        {
            try
            {
                string name = Encoding.UTF8.GetString(Convert.FromBase64String(encodedName));
                if (!int.TryParse(yearsText, out int years) || !IsValidRequest(name, years, serialNumber))
                {
                    return CommandLineArgs.ExitFailure;
                }
                Create(name, years, serialNumber);
                return CommandLineArgs.ExitSuccess;
            }
            catch (Exception)
            {
                return CommandLineArgs.ExitFailure;
            }
        }

        private static byte[] HexToBytes(string hex)
        {
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            }
            return bytes;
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
