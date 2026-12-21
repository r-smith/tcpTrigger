using System;
using System.Collections.Generic;

namespace tcpTrigger
{
    // Sends an email for each batch of detections.
    internal class NotificationEmail : BatchedNotification
    {
        public const int DefaultRateLimitMinutes = 5;
        public const int DefaultWaitSeconds = 30;

        public NotificationEmail()
        {
            Name = "Send email";
            RateLimitMinutes = DefaultRateLimitMinutes;
            WaitSeconds = DefaultWaitSeconds;
        }

        public EmailSendMethod SendMethod { get; set; }

        // Used when sending with SMTP.
        public string SmtpServer { get; set; }
        public int Port { get; set; }
        public EmailSecurity Security { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }

        // Used when sending with Microsoft 365. It signs in with either a client secret or a certificate.
        public string TenantId { get; set; }
        public string ClientId { get; set; }
        public EmailAuthMethod AuthMethod { get; set; }
        public string ClientSecret { get; set; }
        public DateTime? ClientSecretExpires { get; set; }
        public string CertificateThumbprint { get; set; }

        public List<string> Recipients { get; set; } = new List<string>();
        public string FromAddress { get; set; }
        public string FromDisplayName { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }

        // Used for name poisoning detections, which are sent in their own emails.
        public string NamePoisoningSubject { get; set; }
        public string NamePoisoningBody { get; set; }
    }
}
