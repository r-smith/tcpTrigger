using System;
using System.Collections.Generic;

namespace tcpTrigger.GUI.Models
{
    public class NotificationEmail : Notification
    {
        public const int DefaultRateLimitSeconds = 300;
        public const int DefaultWaitSeconds = 30;

        // Filled in for each new email notification.
        public const string DefaultPort = "587";
        public const string DefaultSubject = "tcpTrigger: {SOURCE_IP} probed {SENSOR_NAME}";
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

        // The name poison subject and body, filled in for each new email notification.
        public const string DefaultNamePoisonSubject = "tcpTrigger: {SOURCE_IP} answered a fake name lookup";
        public const string DefaultNamePoisonBody =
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
            RateLimitSeconds = DefaultRateLimitSeconds;
            WaitSeconds = DefaultWaitSeconds;
        }

        // How many days before the client secret expires to show a badge in the settings list.
        private const int SecretBadgeDays = 30;

        private EmailSendMethod _sendMethod;
        public EmailSendMethod SendMethod
        {
            get { return _sendMethod; }
            set
            {
                _sendMethod = value;
                OnSecretBadgeChanged();
            }
        }

        // Used when sending with SMTP.
        public string SmtpServer { get; set; }
        public string Port { get; set; }
        public EmailSecurity Security { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }

        // Used when sending with Microsoft 365.
        public string TenantId { get; set; }
        public string ClientId { get; set; }
        public string ClientSecret { get; set; }
        private DateTime? _clientSecretExpires;
        public DateTime? ClientSecretExpires
        {
            get { return _clientSecretExpires; }
            set
            {
                _clientSecretExpires = value;
                OnSecretBadgeChanged();
            }
        }

        public List<string> Recipients { get; set; } = new List<string>();
        public string FromAddress { get; set; }
        public string FromDisplayName { get; set; }
        public string Subject { get; set; }
        public string Body { get; set; }

        // Used for name poison detections, which are sent in their own emails.
        public string NamePoisonSubject { get; set; }
        public string NamePoisonBody { get; set; }

        public int RateLimitSeconds { get; set; }
        public int WaitSeconds { get; set; }

        public override string WarningBadge
        {
            get
            {
                int? daysLeft = GetSecretDaysLeft();
                if (daysLeft == null || daysLeft < 0 || daysLeft > SecretBadgeDays)
                {
                    return null;
                }
                if (daysLeft == 0)
                {
                    return "Secret expires today";
                }
                if (daysLeft == 1)
                {
                    return "Secret expires tomorrow";
                }
                return $"Secret expires in {daysLeft} days";
            }
        }

        public override string ErrorBadge => GetSecretDaysLeft() < 0 ? "Secret expired" : null;

        // Returns the days until the Microsoft 365 client secret expires, or null if there's no expiry date.
        private int? GetSecretDaysLeft()
        {
            if (SendMethod != EmailSendMethod.Microsoft365 || !ClientSecretExpires.HasValue)
            {
                return null;
            }
            return (int)(ClientSecretExpires.Value.Date - DateTime.Today).TotalDays;
        }

        private void OnSecretBadgeChanged()
        {
            OnPropertyChanged(nameof(WarningBadge));
            OnPropertyChanged(nameof(ErrorBadge));
        }
    }
}
