using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;

namespace tcpTrigger
{
    // Reminds about Microsoft 365 client secrets and certificates that are about to expire. Checks once when started,
    // then every day at 9:00 local time. A reminder is a warning in the event log and an email through the
    // notification itself.
    internal sealed class CredentialReminder
    {
        // How many days before a client secret or certificate expires to remind about it.
        private const int ReminderDays = 7;

        // The local time of the daily check.
        private static readonly TimeSpan s_checkTime = TimeSpan.FromHours(9);

        // The Microsoft 365 email notifications that use a certificate, or have a client secret expiry date.
        private readonly List<NotificationEmail> _notifications = new List<NotificationEmail>();
        private readonly object _lock = new object();
        private Timer _timer;
        private bool _isFirstCheck = true;
        private bool _isStopped;

        public CredentialReminder(List<Notification> notifications)
        {
            foreach (Notification notification in notifications)
            {
                if (notification is NotificationEmail email
                    && email.SendMethod == EmailSendMethod.Microsoft365
                    && (email.AuthMethod == EmailAuthMethod.Certificate || email.ClientSecretExpires.HasValue))
                {
                    _notifications.Add(email);
                }
            }
        }

        // Runs the first check right away on a background thread, so a slow email doesn't hold up the service.
        // With nothing to check, no timer is started.
        public void Start()
        {
            if (_notifications.Count == 0)
            {
                return;
            }

            // The timer is created stopped, then started, so _timer is set before the first check can use it.
            lock (_lock)
            {
                _timer = new Timer(Timer_Tick, null, Timeout.Infinite, Timeout.Infinite);
                _timer.Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            }
        }

        public void Stop()
        {
            lock (_lock)
            {
                _isStopped = true;
                _timer?.Dispose();
            }
        }

        private void Timer_Tick(object state)
        {
            bool isFirstCheck;
            lock (_lock)
            {
                if (_isStopped)
                {
                    return;
                }
                isFirstCheck = _isFirstCheck;
                _isFirstCheck = false;
            }

            // An exception on a timer thread would end the service, so it's logged instead.
            try
            {
                Check(isFirstCheck);
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    "tcpTrigger failed to check for expiring Microsoft 365 client secrets and certificates."
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.CredentialCheckFailed);
            }

            lock (_lock)
            {
                if (!_isStopped)
                {
                    _timer.Change(GetTimeUntilNextCheck(), Timeout.InfiniteTimeSpan);
                }
            }
        }

        // The first check reminds about every client secret or certificate that expires within ReminderDays, or has
        // expired. The daily check reminds about one only on the day it's ReminderDays away.
        private void Check(bool isFirstCheck)
        {
            foreach (NotificationEmail email in _notifications)
            {
                bool isCertificate = email.AuthMethod == EmailAuthMethod.Certificate;
                string issuedTo = null;
                DateTime? expiryDate = isCertificate ? GetCertificateExpiry(email, out issuedTo) : email.ClientSecretExpires;
                if (!expiryDate.HasValue)
                {
                    // The certificate wasn't found. The service already warned about that when it started.
                    continue;
                }

                DateTime expires = expiryDate.Value.Date;
                int daysLeft = (int)(expires - DateTime.Today).TotalDays;
                bool isReminderDue = isFirstCheck ? daysLeft <= ReminderDays : daysLeft == ReminderDays;
                if (!isReminderDue)
                {
                    continue;
                }

                string credential = isCertificate ? "certificate" : "client secret";
                string steps = isCertificate
                    ? "Create a new certificate and upload it to the app registration in Microsoft Entra. Give "
                        + @"NT SERVICE\tcpTrigger Read access to its private key. Then update the notification in tcpTrigger "
                        + "with the new certificate."
                    : "Create a new client secret for the app registration in Microsoft Entra. Then update the notification "
                        + "in tcpTrigger with the new secret and its expiry date.";
                string details =
                    $"Expiration date: {expires.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture)}{Environment.NewLine}"
                    + (isCertificate
                        ? $"Certificate issued to: {issuedTo}{Environment.NewLine}Certificate thumbprint: {email.CertificateThumbprint}{Environment.NewLine}"
                        : string.Empty)
                    + $"Tenant ID: {email.TenantId}{Environment.NewLine}"
                    + $"Client ID: {email.ClientId}";

                string status = daysLeft >= 0
                    ? $"is expiring {DescribeTimeLeft(daysLeft)}."
                    : $"has expired, so the notification can't send email until it has a new {credential}.";
                Logger.WriteWarning(
                    $"The Microsoft 365 {credential} for the notification '{email.Name}' {status}"
                    + $"{Environment.NewLine}{Environment.NewLine}{steps}{Environment.NewLine}{Environment.NewLine}"
                    + $"Notification: {email.Name}{Environment.NewLine}{details}",
                    isCertificate ? Logger.EventCode.CertificateExpiring : Logger.EventCode.ClientSecretExpiring);

                // An expired secret or certificate can't send the reminder, so only the warning is written.
                if (daysLeft >= 0)
                {
                    EmailNotifier.SendReminder(
                        email,
                        $"tcpTrigger: Microsoft 365 {credential} expiring {DescribeTimeLeft(daysLeft)}",
                        $"The Microsoft 365 {credential} for the tcpTrigger notification '{email.Name}' on {Environment.MachineName} "
                        + $"is expiring {DescribeTimeLeft(daysLeft)}."
                        + $"{Environment.NewLine}{Environment.NewLine}{steps}{Environment.NewLine}{Environment.NewLine}{details}");
                }
            }
        }

        // Returns the expiry date of the notification's certificate, or null if the certificate can't be found.
        // `issuedTo` is the name certlm.msc shows in its Issued To column.
        private static DateTime? GetCertificateExpiry(NotificationEmail email, out string issuedTo)
        {
            issuedTo = null;
            try
            {
                using (X509Certificate2 certificate = Microsoft365Sender.FindCertificate(email.CertificateThumbprint))
                {
                    issuedTo = certificate.GetNameInfo(X509NameType.SimpleName, false);
                    return certificate.NotAfter;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is CryptographicException)
            {
                return null;
            }
        }

        // Describes how soon a client secret or certificate that hasn't expired yet expires: "in 7 days", "tomorrow", or "today".
        private static string DescribeTimeLeft(int daysLeft)
        {
            if (daysLeft > 1)
            {
                return $"in {daysLeft} days";
            }
            return daysLeft == 1 ? "tomorrow" : "today";
        }

        // Returns how long until the next daily check. It's worked out in UTC, so a daylight saving time change
        // doesn't move the check off 9:00. A check that runs a little early or late still waits for the next day.
        private static TimeSpan GetTimeUntilNextCheck()
        {
            DateTime now = DateTime.Now;
            DateTime next = now.Date + s_checkTime;
            if (next <= now.AddMinutes(1))
            {
                next = next.AddDays(1);
            }
            return next.ToUniversalTime() - DateTime.UtcNow;
        }
    }
}
