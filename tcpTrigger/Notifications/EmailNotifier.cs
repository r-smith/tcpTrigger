using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Mail;

namespace tcpTrigger
{
    // Sends the emails for email notifications.
    internal static class EmailNotifier
    {
        // Sends the notification's email for a batch of detections. Errors are logged, not thrown.
        public static void Send(NotificationEmail email, IPAddress sourceIp, DetectionSummary summary)
        {
            // Where the email is sent through, for the log.
            string route = email.SendMethod == EmailSendMethod.Microsoft365
                ? "Microsoft 365"
                : $"{email.SmtpServer}:{email.Port}";

            // Pick the subject and body. Name poisoning has its own, if they're set.
            bool useNamePoisoning = summary.Detections[0].MatchType == PacketMatch.NamePoisoning
                && !(string.IsNullOrEmpty(email.NamePoisoningSubject) && string.IsNullOrEmpty(email.NamePoisoningBody));
            string subject = useNamePoisoning ? email.NamePoisoningSubject : email.Subject;
            string body = useNamePoisoning ? email.NamePoisoningBody : email.Body;

            try
            {
                using (MailMessage message = CreateMessage(email))
                {
                    message.Subject = UserVariableExpansion.GetExpandedString(subject ?? string.Empty, sourceIp, summary);
                    message.Body = UserVariableExpansion.GetExpandedString(body ?? string.Empty, sourceIp, summary);
                    List<string> rejected = SendMessage(email, message);

                    Logger.Write(
                        $"An email notification was sent through {route}."
                        + $"{Environment.NewLine}{Environment.NewLine}"
                        + $"Notification: {email.Name}{Environment.NewLine}"
                        + $"Source: {sourceIp?.ToString() ?? "Multiple sources"}{Environment.NewLine}"
                        + $"Recipients: {string.Join(", ", message.To)}{Environment.NewLine}"
                        + $"Detections: {summary.Count}",
                        Logger.EventCode.EmailSent);

                    // Warn about any recipients the server rejected. The email was still sent to the others.
                    if (rejected.Count > 0)
                    {
                        Logger.WriteWarning(
                            "The mail server rejected some recipients of an email notification. The email was sent to the others."
                            + $"{Environment.NewLine}{Environment.NewLine}"
                            + $"Notification: {email.Name}{Environment.NewLine}"
                            + $"Rejected recipients:{Environment.NewLine}"
                            + string.Join(Environment.NewLine, rejected),
                            Logger.EventCode.EmailRecipientsRejected);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    $"tcpTrigger failed to send the email notification through {route}."
                    + $"{Environment.NewLine}{Environment.NewLine}Notification: {email.Name}"
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}"
                    + (ex.InnerException != null ? $"{Environment.NewLine}{ex.InnerException.Message}" : string.Empty),
                    Logger.EventCode.EmailSendFailed);
            }
        }

        // Sends a reminder that the notification's Microsoft 365 client secret or certificate is about to expire,
        // through the notification itself. Errors are logged, not thrown.
        public static void SendReminder(NotificationEmail email, string subject, string body)
        {
            try
            {
                using (MailMessage message = CreateMessage(email))
                {
                    message.Subject = subject;
                    message.Body = body;
                    SendMessage(email, message);

                    Logger.Write(
                        "A Microsoft 365 expiry reminder email was sent."
                        + $"{Environment.NewLine}{Environment.NewLine}"
                        + $"Notification: {email.Name}{Environment.NewLine}"
                        + $"Recipients: {string.Join(", ", message.To)}",
                        Logger.EventCode.EmailSent);
                }
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    "tcpTrigger failed to send the Microsoft 365 expiry reminder email."
                    + $"{Environment.NewLine}{Environment.NewLine}Notification: {email.Name}"
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}",
                    Logger.EventCode.EmailSendFailed);
            }
        }

        // Sends a test email the GUI asked for, and logs the result for the GUI to show. The notification's Subject and
        // Body are the finished test message. Errors are logged, not thrown.
        public static void SendTest(NotificationEmail email)
        {
            try
            {
                using (MailMessage message = CreateMessage(email))
                {
                    message.Subject = email.Subject ?? string.Empty;
                    message.Body = email.Body ?? string.Empty;
                    SendMessage(email, message);

                    Logger.Write(
                        $"Microsoft 365 accepted the test email for {string.Join(", ", message.To)}.",
                        Logger.EventCode.TestEmailSent);
                }
            }
            catch (Exception ex)
            {
                Logger.WriteError(
                    "The test email failed to send through Microsoft 365."
                    + $"{Environment.NewLine}{Environment.NewLine}{ex.Message}"
                    + (ex.InnerException != null ? $"{Environment.NewLine}{ex.InnerException.Message}" : string.Empty),
                    Logger.EventCode.TestEmailFailed);
            }
        }

        // Returns a message from the notification's from address to its recipients, without a subject or body.
        private static MailMessage CreateMessage(NotificationEmail email)
        {
            MailMessage message = new MailMessage
            {
                From = string.IsNullOrWhiteSpace(email.FromDisplayName)
                    ? new MailAddress(email.FromAddress)
                    : new MailAddress(email.FromAddress, email.FromDisplayName)
            };
            foreach (string recipient in email.Recipients)
            {
                if (!string.IsNullOrWhiteSpace(recipient))
                {
                    message.To.Add(recipient.Trim());
                }
            }
            return message;
        }

        // Sends the message with the notification's send method. Returns any rejected recipients.
        // Microsoft 365 doesn't report rejected recipients when sending. The mailbox gets a bounce email later instead.
        private static List<string> SendMessage(NotificationEmail email, MailMessage message)
        {
            if (email.SendMethod == EmailSendMethod.Microsoft365)
            {
                if (email.AuthMethod == EmailAuthMethod.Certificate)
                {
                    Microsoft365Sender.SendWithCertificate(email.TenantId, email.ClientId, email.CertificateThumbprint, message);
                }
                else
                {
                    Microsoft365Sender.Send(email.TenantId, email.ClientId, email.ClientSecret, message);
                }
                return new List<string>();
            }
            return SmtpSender.Send(email.SmtpServer, email.Port, email.Security, email.Username, email.Password, message);
        }
    }
}
