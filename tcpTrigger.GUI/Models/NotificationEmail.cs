using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace tcpTrigger.GUI.Models
{
    public class NotificationEmail : Notification
    {
        public const int DefaultRateLimitMinutes = 5;
        public const int DefaultWaitSeconds = 30;

        // Filled in for each new email notification.
        public const string DefaultPort = "587";
        public const string DefaultSubject = "Alert: Suspicious network activity from {SOURCE_IP}";
        public const string DefaultBody =
            "tcpTrigger caught {SOURCE_IP} probing {SENSOR_NAME}.\r\n"
            + "\r\n"
            + "Suspicious IP: {SOURCE_IP}\r\n"
            + "Hostname: {SOURCE_HOSTNAME|Unknown}\r\n"
            + "OS guess: {SOURCE_OS_GUESS}\r\n"
            + "Probed services: {DESTINATION_SERVICES}\r\n"
            + "\r\n"
            + "Detections:\r\n"
            + "{DETECTION_LOG}";

        // The name poisoning subject and body, filled in for each new email notification.
        public const string DefaultNamePoisoningSubject = "Alert: Name poisoning from {SOURCE_IP}";
        public const string DefaultNamePoisoningBody =
            "tcpTrigger caught {SOURCE_IP} answering a lookup for {LOOKUP_NAME}, a name that doesn't exist. "
            + "This usually means a name poisoning tool like Responder is running.\r\n"
            + "\r\n"
            + "Suspicious IP: {SOURCE_IP}\r\n"
            + "Hostname: {SOURCE_HOSTNAME|Unknown}\r\n"
            + "OS guess: {SOURCE_OS_GUESS}\r\n"
            + "Lookup name: {LOOKUP_NAME}\r\n"
            + "Answered with: {ANSWERED_ADDRESS}\r\n"
            + "\r\n"
            + "Detections:\r\n"
            + "{DETECTION_LOG}";

        public NotificationEmail()
        {
            Type = NotificationType.Email;
            Name = "Send email";
            RateLimitMinutes = DefaultRateLimitMinutes;
            WaitSeconds = DefaultWaitSeconds;
        }

        // How many days before the client secret or certificate expires to show a badge in the settings list.
        private const int ExpiryBadgeDays = 30;

        private EmailSendMethod _sendMethod;
        public EmailSendMethod SendMethod
        {
            get { return _sendMethod; }
            set
            {
                _sendMethod = value;
                OnBadgeChanged();
            }
        }

        // Used when sending with SMTP.
        public string SmtpServer { get; set; }
        public string Port { get; set; }
        public EmailSecurity Security { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }

        // Used when sending with Microsoft 365. It signs in with either a client secret or a certificate.
        public string TenantId { get; set; }
        public string ClientId { get; set; }
        private EmailAuthMethod _authMethod;
        public EmailAuthMethod AuthMethod
        {
            get { return _authMethod; }
            set
            {
                _authMethod = value;
                OnBadgeChanged();
            }
        }
        private string _certificateThumbprint;
        public string CertificateThumbprint
        {
            get { return _certificateThumbprint; }
            set
            {
                _certificateThumbprint = value;
                _certificateExpires = GetCertificateExpiry(value);
                OnBadgeChanged();
            }
        }

        // The certificate's expiry date, or null if it isn't found. Looked up when the thumbprint is set, so drawing
        // the badges doesn't read the certificate store. Not saved to the configuration.
        private DateTime? _certificateExpires;
        public string ClientSecret { get; set; }
        private DateTime? _clientSecretExpires;
        public DateTime? ClientSecretExpires
        {
            get { return _clientSecretExpires; }
            set
            {
                _clientSecretExpires = value;
                OnBadgeChanged();
            }
        }

        public List<string> Recipients { get; set; } = new List<string>();
        public string FromAddress { get; set; }
        public string FromDisplayName { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }

        // Used for name poisoning detections, which are sent in their own emails.
        public string NamePoisoningSubject { get; set; }
        public string NamePoisoningBody { get; set; }

        public int RateLimitMinutes { get; set; }
        public int WaitSeconds { get; set; }

        public override string WarningBadge
        {
            get
            {
                int? daysLeft = GetDaysLeft();
                if (daysLeft == null || daysLeft < 0 || daysLeft > ExpiryBadgeDays)
                {
                    return null;
                }
                string credential = UsesCertificate ? "Certificate" : "Secret";
                if (daysLeft == 0)
                {
                    return $"{credential} expires today";
                }
                if (daysLeft == 1)
                {
                    return $"{credential} expires tomorrow";
                }
                return $"{credential} expires in {daysLeft} days";
            }
        }

        public override string ErrorBadge
        {
            get
            {
                if (UsesCertificate && !_certificateExpires.HasValue)
                {
                    return "Certificate not found";
                }
                if (GetDaysLeft() < 0)
                {
                    return UsesCertificate ? "Certificate expired" : "Secret expired";
                }
                return null;
            }
        }

        // True if it sends with Microsoft 365 and signs in with a certificate.
        private bool UsesCertificate =>
            SendMethod == EmailSendMethod.Microsoft365 && AuthMethod == EmailAuthMethod.Certificate;

        // Returns the days until the Microsoft 365 client secret or certificate expires, or null if it doesn't send
        // with Microsoft 365, the secret has no expiry date, or the certificate isn't found.
        private int? GetDaysLeft()
        {
            if (SendMethod != EmailSendMethod.Microsoft365)
            {
                return null;
            }
            DateTime? expires = UsesCertificate ? _certificateExpires : ClientSecretExpires;
            return expires.HasValue ? (int)(expires.Value.Date - DateTime.Today).TotalDays : (int?)null;
        }

        // Returns the expiry date of the certificate with this thumbprint in Local Computer > Personal, or null if
        // it isn't there or has no private key. Only its public details are read, so no admin rights are needed.
        private static DateTime? GetCertificateExpiry(string thumbprint)
        {
            if (string.IsNullOrWhiteSpace(thumbprint))
            {
                return null;
            }
            try
            {
                using (X509Certificate2 certificate = Microsoft365Sender.FindCertificate(thumbprint))
                {
                    return certificate.NotAfter;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is CryptographicException)
            {
                return null;
            }
        }

        private void OnBadgeChanged()
        {
            OnPropertyChanged(nameof(WarningBadge));
            OnPropertyChanged(nameof(ErrorBadge));
        }
    }
}
