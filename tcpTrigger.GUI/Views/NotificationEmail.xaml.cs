using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Services;
using tcpTrigger.GUI.Validation;
using tcpTrigger.GUI.Views.Controls;
using tcpTrigger.GUI.Views.Dialogs;

namespace tcpTrigger.GUI.Views
{
    public partial class NotificationEmail : UserControl, INotificationHandler
    {
        // Variables that can go in the subject and body.
        private static readonly string[] s_variables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}", "{DESTINATION_IP}",
            "{DESTINATION_MAC}", "{DESTINATION_SERVICES}", "{DETECTION_TYPE}", "{DETECTION_COUNT}", "{DETECTION_LOG}"
        };

        // Variables that can go in the name poisoning subject and body.
        private static readonly string[] s_namePoisoningVariables =
        {
            "{SENSOR_NAME}", "{SOURCE_IP}", "{SOURCE_HOSTNAME}", "{SOURCE_OS_GUESS}", "{DESTINATION_IP}",
            "{DESTINATION_MAC}", "{LOOKUP_NAME}", "{ANSWERED_ADDRESS}", "{DETECTION_COUNT}", "{DETECTION_LOG}"
        };

        // The text box a clicked variable goes into: the subject or the body, whichever had the
        // focus last.
        private TextBox _variableTarget;

        // Whether name poisoning is checked on the Detect page. If it is, the name poisoning subject and
        // body can be edited and are checked.
        private readonly bool _isNamePoisoningEnabled;

        // The OID of an RSA public key. Microsoft 365 sign-in only works with RSA certificates.
        private const string RsaKeyOid = "1.2.840.113549.1.1.1";

        // The certificate list's entry for a saved thumbprint that isn't in the store, or null if there isn't one.
        private ComboBoxItem _certificateNotFound;

        public NotificationEmail(bool isNamePoisoningEnabled)
        {
            InitializeComponent();
            _isNamePoisoningEnabled = isNamePoisoningEnabled;
            SetUpVariables();
            DataContext = new Models.NotificationEmail
            {
                IsEnabled = true,
                Port = Models.NotificationEmail.DefaultPort,
                Security = EmailSecurity.StartTls,
                Subject = Models.NotificationEmail.DefaultSubject,
                Body = Models.NotificationEmail.DefaultBody,
                NamePoisoningSubject = Models.NotificationEmail.DefaultNamePoisoningSubject,
                NamePoisoningBody = Models.NotificationEmail.DefaultNamePoisoningBody
            };
            LoadCertificates(null);
        }

        public NotificationEmail(Models.NotificationEmail notification, bool isNamePoisoningEnabled)
        {
            InitializeComponent();
            _isNamePoisoningEnabled = isNamePoisoningEnabled;
            SetUpVariables();
            DataContext = notification;

            Recipients.Text = string.Join(",", notification.Recipients);
            Password.Password = notification.Password;
            ClientSecret.Password = notification.ClientSecret;
            ClientSecretExpires.Text = notification.ClientSecretExpires?.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture);
            LoadCertificates(notification.CertificateThumbprint);

            if (notification.SendMethod == EmailSendMethod.Microsoft365)
            {
                SendWithMicrosoft365.IsSelected = true;
            }
            if (notification.AuthMethod == EmailAuthMethod.Certificate)
            {
                SignInWithCertificate.IsChecked = true;
            }

            switch (notification.Security)
            {
                case EmailSecurity.StartTls:
                    EncryptionStartTls.IsSelected = true;
                    break;
                case EmailSecurity.Tls:
                    EncryptionTls.IsSelected = true;
                    break;
                default:
                    EncryptionNone.IsSelected = true;
                    break;
            }
        }

        private void SetUpVariables()
        {
            _variableTarget = Body;
            VariableList.Variables = s_variables;
            VariableList.VariableClicked += (sender, variable) => VariablePicker.InsertInto(_variableTarget, variable);
            MessageForRow.Visibility = _isNamePoisoningEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private void VariableTarget_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            _variableTarget = (TextBox)sender;
        }

        // Switches between the connection and name poisoning messages, and points the variables at the
        // body that's shown.
        private void MessageFor_Checked(object sender, RoutedEventArgs e)
        {
            // Skip the check made while the form is created, before the rest of it exists.
            if (VariableList == null)
            {
                return;
            }

            if (MessageForNamePoisoning.IsChecked == true)
            {
                _variableTarget = NamePoisoningBody;
                VariableList.Variables = s_namePoisoningVariables;
            }
            else
            {
                _variableTarget = Body;
                VariableList.Variables = s_variables;
            }
        }

        // When the security setting changes, fills in its usual port. A port the user typed is kept.
        private void Security_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // Skip the selection made while the form is set up.
            if (!IsLoaded || e.RemovedItems.Count == 0 || e.AddedItems.Count == 0)
            {
                return;
            }

            string port = Port.Text.Trim();
            if (port.Length == 0 || port == GetUsualPort(e.RemovedItems[0]))
            {
                Port.Text = GetUsualPort(e.AddedItems[0]);
            }
        }

        // Returns the port usually used with a security option.
        private string GetUsualPort(object securityItem)
        {
            if (securityItem == EncryptionTls)
            {
                return "465";
            }
            if (securityItem == EncryptionStartTls)
            {
                return "587";
            }
            return "25";
        }

        // Returns the selected send method.
        private EmailSendMethod GetSelectedSendMethod()
        {
            return SendWithMicrosoft365.IsSelected ? EmailSendMethod.Microsoft365 : EmailSendMethod.Smtp;
        }

        private EmailAuthMethod GetSelectedAuthMethod()
        {
            return SignInWithCertificate.IsChecked == true ? EmailAuthMethod.Certificate : EmailAuthMethod.ClientSecret;
        }

        // Returns the selected certificate's thumbprint, or null if none is selected.
        private string GetSelectedThumbprint()
        {
            return (CertificateList.SelectedItem as ComboBoxItem)?.Tag as string;
        }

        // Fills the certificate list with the RSA certificates in Local Computer > Personal that have a private key,
        // and selects the one with `selectedThumbprint`. If that certificate isn't in the store, it's listed as not
        // found, so the saved thumbprint is kept and shown.
        private void LoadCertificates(string selectedThumbprint)
        {
            string selected = new string((selectedThumbprint ?? string.Empty).Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
            ComboBoxItem selectedItem = null;
            CertificateList.Items.Clear();
            _certificateNotFound = null;

            // Each certificate's entry, with its Issued To name and expiry date to sort by.
            List<(string Name, DateTime Expires, ComboBoxItem Item)> entries = new List<(string Name, DateTime Expires, ComboBoxItem Item)>();
            try
            {
                using (X509Store store = new X509Store(StoreName.My, StoreLocation.LocalMachine))
                {
                    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                    foreach (X509Certificate2 certificate in store.Certificates)
                    {
                        using (certificate)
                        {
                            if (!certificate.HasPrivateKey || certificate.PublicKey.Oid.Value != RsaKeyOid)
                            {
                                continue;
                            }

                            // The thumbprint is in the tooltip, for telling apart certificates with the same name and
                            // expiry date.
                            string name = certificate.GetNameInfo(X509NameType.SimpleName, false);
                            string expiry = certificate.NotAfter < DateTime.Now ? "expired" : "expires";
                            string thumbprint = certificate.Thumbprint;
                            ComboBoxItem item = new ComboBoxItem
                            {
                                Content = $"{name} [{expiry} {certificate.NotAfter.ToString(ConfigNames.DateFormat, CultureInfo.InvariantCulture)}]",
                                ToolTip = $"Thumbprint: {thumbprint}",
                                Tag = thumbprint
                            };
                            entries.Add((name, certificate.NotAfter, item));
                            if (thumbprint == selected)
                            {
                                selectedItem = item;
                            }
                        }
                    }
                }
            }
            catch (CryptographicException)
            {
                // The store couldn't be opened, so the list only has the saved thumbprint, if any.
            }

            // Sorted by Issued To name, then by expiry date.
            foreach (ComboBoxItem item in entries
                .OrderBy(entry => entry.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(entry => entry.Expires)
                .Select(entry => entry.Item))
            {
                CertificateList.Items.Add(item);
            }

            if (selectedItem == null && selected.Length > 0)
            {
                _certificateNotFound = new ComboBoxItem
                {
                    Content = $"Not found on this computer: {selected}",
                    ToolTip = $"Thumbprint: {selected}",
                    Tag = selected
                };
                CertificateList.Items.Insert(0, _certificateNotFound);
                selectedItem = _certificateNotFound;
            }
            CertificateList.SelectedItem = selectedItem;
        }

        private void RefreshCertificates_Click(object sender, RoutedEventArgs e)
        {
            LoadCertificates(GetSelectedThumbprint());
        }

        private void CreateCertificate_Click(object sender, RoutedEventArgs e)
        {
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            DialogCreateCertificate dialog = new DialogCreateCertificate();
            dialog.CancelClick += (s, args) => window.CloseOverlay();
            dialog.CreateClick += async (s, args) => await CreateCertificateAsync(window, dialog);
            window.ShowOverlay(dialog);
        }

        // Creates the certificate from the dialog's fields, saves its .cer as this user, then selects it and says
        // what's left to do. If it isn't created, the dialog stays open with the reason, or without one if the UAC
        // prompt was declined.
        private async Task CreateCertificateAsync(EditorWindow window, DialogCreateCertificate dialog)
        {
            string name = dialog.NameText;
            string cerPath = dialog.PathText;
            string serialNumber = CertificateCreator.NewSerialNumber();

            dialog.SetBusy(true);
            (bool Created, string Error) result =
                await SettingsWindow.Instance.CreateCertificateAsync(name, dialog.Years, serialNumber);
            dialog.SetBusy(false);
            if (!result.Created)
            {
                if (result.Error != null)
                {
                    dialog.ShowError(result.Error);
                }
                return;
            }

            // The certificate exists now, so the dialog closes whether or not the .cer can be saved.
            window.CloseOverlay();
            string thumbprint = null;
            string saveError = null;
            try
            {
                using (X509Certificate2 certificate = CertificateCreator.FindBySerialNumber(serialNumber))
                {
                    thumbprint = certificate.Thumbprint;
                    File.WriteAllBytes(cerPath, certificate.Export(X509ContentType.Cert));
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException
                || ex is InvalidOperationException || ex is CryptographicException)
            {
                saveError = ex.Message;
            }

            LoadCertificates(thumbprint ?? GetSelectedThumbprint());
            if (saveError != null)
            {
                window.ShowMessage(
                    "Certificate created",
                    $"{name} was created, but its .cer file couldn't be saved.{Environment.NewLine}{Environment.NewLine}"
                    + $"{saveError}{Environment.NewLine}{Environment.NewLine}"
                    + "To get the .cer, export the certificate from certlm.msc without its private key.");
                return;
            }
            window.ShowMessage(
                "Certificate created",
                $"{name} is selected, and the tcpTrigger service can read its private key.{Environment.NewLine}{Environment.NewLine}"
                + $"Next, upload the .cer file to your app registration's Certificates & secrets:{Environment.NewLine}{Environment.NewLine}"
                + cerPath,
                cerPath);
        }

        // Shows the selected certificate's thumbprint in the list's tooltip, so it can be seen while the list is
        // closed.
        private void CertificateList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            CertificateList.ToolTip = (CertificateList.SelectedItem as ComboBoxItem)?.ToolTip;
        }

        // Returns the selected security option.
        private EmailSecurity GetSelectedSecurity()
        {
            if (EncryptionTls.IsSelected)
            {
                return EmailSecurity.Tls;
            }
            if (EncryptionStartTls.IsSelected)
            {
                return EmailSecurity.StartTls;
            }
            return EmailSecurity.None;
        }

        // Sends a test email with the settings on the form, and shows the result. The test sends the message the
        // switch shows: for connections or for name poisoning.
        private async void Test_Click(object sender, RoutedEventArgs e)
        {
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            bool isNamePoisoning = MessageForNamePoisoning.IsChecked == true;
            ValidationOutcome validation = ValidateSendInputs();
            if (validation.IsValid)
            {
                validation = ValidateMessage(isNamePoisoning);
            }
            if (!validation.IsValid)
            {
                window.ShowErrorDialog(validation);
                return;
            }

            // Read the form now. The send runs on a background thread, which can't read it.
            bool isMicrosoft365 = GetSelectedSendMethod() == EmailSendMethod.Microsoft365;
            bool useCertificate = isMicrosoft365 && GetSelectedAuthMethod() == EmailAuthMethod.Certificate;
            string server = Server.Text.Trim();
            EmailSecurity security = GetSelectedSecurity();
            string username = Username.Text;
            string password = Password.Password;
            string tenantId = TenantId.Text.Trim();
            string clientId = ClientId.Text.Trim();
            string clientSecret = ClientSecret.Password;
            string thumbprint = GetSelectedThumbprint();
            string acceptedBy = isMicrosoft365 ? "Microsoft 365" : "The mail server";

            // Keep the button's width while it shows the shorter "Sending..." text.
            object buttonContent = TestButton.Content;
            double buttonMinWidth = TestButton.MinWidth;
            TestButton.MinWidth = TestButton.ActualWidth;
            TestButton.Content = "Sending...";
            TestButton.IsEnabled = false;
            try
            {
                using (MailMessage message = CreateTestMessage(isNamePoisoning))
                {
                    // Only the tcpTrigger service can read the certificate's private key, so it sends this test.
                    if (useCertificate)
                    {
                        await SendCertificateTestAsync(window, message, tenantId, clientId, thumbprint);
                        return;
                    }

                    // Microsoft 365 doesn't report rejected recipients when sending.
                    List<string> rejected;
                    if (isMicrosoft365)
                    {
                        await Task.Run(() => Microsoft365Sender.Send(tenantId, clientId, clientSecret, message));
                        rejected = new List<string>();
                    }
                    else
                    {
                        int port = int.Parse(Port.Text);
                        rejected = await Task.Run(() => SmtpSender.Send(server, port, security, username, password, message));
                    }

                    if (rejected.Count == 0)
                    {
                        window.ShowMessage(
                            "Test email sent",
                            $"{acceptedBy} accepted the test email for {string.Join(", ", message.To)}.{Environment.NewLine}{Environment.NewLine}"
                            + "If it doesn't arrive, check the spam or junk folder.");
                    }
                    else
                    {
                        string text = "The mail server accepted the test email, but rejected these recipients:"
                            + Environment.NewLine + Environment.NewLine
                            + string.Join(Environment.NewLine, rejected);
                        window.ShowMessage("Test email sent", text, text);
                    }
                }
            }
            catch (Exception ex)
            {
                string text = GetErrorText(ex);
                window.ShowMessage("Test email failed", text, text);
            }
            finally
            {
                TestButton.Content = buttonContent;
                TestButton.MinWidth = buttonMinWidth;
                TestButton.IsEnabled = true;
            }
        }

        // Has the tcpTrigger service send the test message with the certificate, then shows the result.
        private static async Task SendCertificateTestAsync(
            EditorWindow window, MailMessage message, string tenantId, string clientId, string thumbprint)
        {
            TestEmailFile test = new TestEmailFile
            {
                TenantId = tenantId,
                ClientId = clientId,
                CertificateThumbprint = thumbprint,
                FromAddress = message.From.Address,
                FromDisplayName = message.From.DisplayName,
                Recipients = message.To.Select(address => address.Address).ToList(),
                Subject = message.Subject,
                Body = message.Body
            };

            (bool Sent, string Message) result = await SettingsWindow.Instance.SendTestEmailAsync(test);
            if (result.Sent)
            {
                window.ShowMessage(
                    "Test email sent",
                    $"{result.Message}{Environment.NewLine}{Environment.NewLine}If it doesn't arrive, check the spam or junk folder.");
            }
            else
            {
                window.ShowMessage("Test email failed", result.Message, result.Message);
            }
        }

        // The test email: the subject and body with sample values in place of the variables. Both are marked as a
        // test, so it isn't mistaken for a real detection.
        private MailMessage CreateTestMessage(bool isNamePoisoning)
        {
            string fromAddress = FromAddress.Text.Trim();
            MailMessage message = new MailMessage
            {
                From = string.IsNullOrWhiteSpace(FromDisplayName.Text)
                    ? new MailAddress(fromAddress)
                    : new MailAddress(fromAddress, FromDisplayName.Text.Trim()),
                Subject = "[Test] " + TemplateInput.GetSampleText((isNamePoisoning ? NamePoisoningSubject : Subject).Text),
                Body = "[Test] " + TemplateInput.GetSampleText((isNamePoisoning ? NamePoisoningBody : Body).Text)
            };
            foreach (string recipient in EmailInput.ParseRecipients(Recipients.Text))
            {
                message.To.Add(recipient);
            }
            return message;
        }

        // Returns the error's message, followed by the messages of the errors inside it, one per line.
        // SmtpClient's own message is often just "Failure sending mail.", with the cause inside.
        private static string GetErrorText(Exception ex)
        {
            List<string> messages = new List<string>();
            for (Exception current = ex; current != null; current = current.InnerException)
            {
                if (!messages.Contains(current.Message))
                {
                    messages.Add(current.Message);
                }
            }
            return string.Join(Environment.NewLine, messages);
        }

        // Start with the name textbox selected.
        private void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            FriendlyName.Focus();
            FriendlyName.CaretIndex = FriendlyName.Text.Length;
        }

        // Copies the inputs into the new notification and returns it.
        public Notification GetNotificationData()
        {
            UpdateNotificationData();
            return (Notification)DataContext;
        }

        public void UpdateNotificationData()
        {
            Port.Text = Port.Text.Trim();
            TenantId.Text = TenantId.Text.Trim();
            ClientId.Text = ClientId.Text.Trim();

            // Inputs without a binding.
            if (DataContext is Models.NotificationEmail notification)
            {
                notification.SendMethod = GetSelectedSendMethod();
                notification.AuthMethod = GetSelectedAuthMethod();
                notification.CertificateThumbprint = GetSelectedThumbprint();
                notification.Password = Password.Password;
                notification.ClientSecret = ClientSecret.Password;
                notification.ClientSecretExpires = EmailInput.TryParseDate(ClientSecretExpires.Text, out DateTime expires)
                    ? expires
                    : (DateTime?)null;
                notification.Recipients = EmailInput.ParseRecipients(Recipients.Text);
                notification.Security = GetSelectedSecurity();

                // ValidateInputs has already checked that these are valid numbers.
                if (int.TryParse(RateLimitMinutes.Text, out int rateLimit))
                {
                    notification.RateLimitMinutes = rateLimit;
                }
                if (int.TryParse(WaitSeconds.Text, out int seconds))
                {
                    notification.WaitSeconds = seconds;
                }
            }

            // The bindings are explicit, so copy the inputs now.
            EnabledState.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateSource();
            FriendlyName.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Server.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Port.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Username.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            TenantId.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            ClientId.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            FromAddress.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            FromDisplayName.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Subject.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Body.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            NamePoisoningSubject.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            NamePoisoningBody.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }

        public ValidationOutcome ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(FriendlyName.Text))
            {
                return ValidationOutcome.Invalid("Please enter a notification name.", FriendlyName);
            }

            ValidationOutcome validation = ValidateSendInputs();
            if (!validation.IsValid)
            {
                return validation;
            }

            validation = ValidateMessage(isNamePoisoning: false);
            if (!validation.IsValid)
            {
                return validation;
            }

            if (_isNamePoisoningEnabled)
            {
                validation = ValidateMessage(isNamePoisoning: true);
                if (!validation.IsValid)
                {
                    return validation;
                }
            }

            if (!EmailInput.IsValidRateLimit(RateLimitMinutes.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how often an email can be sent, between {EmailInput.MinRateLimitMinutes} and {EmailInput.MaxRateLimitMinutes} minutes.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is one email every {Models.NotificationEmail.DefaultRateLimitMinutes} minutes.",
                    RateLimitMinutes);
            }

            if (!EmailInput.IsValidWaitSeconds(WaitSeconds.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how long to collect detections before sending, between {EmailInput.MinWaitSeconds} and {EmailInput.MaxWaitSeconds} seconds.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is {Models.NotificationEmail.DefaultWaitSeconds} seconds.",
                    WaitSeconds);
            }

            return ValidationOutcome.ValidResult;
        }

        // Checks one message: for connections or for name poisoning. The subject and body are required, and both are
        // checked for mistakes, such as an unknown variable or a block with no end.
        private ValidationOutcome ValidateMessage(bool isNamePoisoning)
        {
            RadioButton messageFor = isNamePoisoning ? MessageForNamePoisoning : MessageForConnections;
            TextBox subject = isNamePoisoning ? NamePoisoningSubject : Subject;
            TextBox body = isNamePoisoning ? NamePoisoningBody : Body;
            string fieldPrefix = isNamePoisoning ? "name poisoning " : string.Empty;
            string usedFor = isNamePoisoning ? "name poisoning detections" : "sent notifications";

            if (string.IsNullOrWhiteSpace(subject.Text))
            {
                return Invalid(messageFor, $"Please enter an email subject to use for {usedFor}.", subject);
            }

            if (string.IsNullOrWhiteSpace(body.Text))
            {
                return Invalid(messageFor, $"Please enter an email body to use for {usedFor}.", body);
            }

            string subjectMistake = TemplateInput.FindSingleLineMistake(subject.Text, fieldPrefix + "email subject");
            if (subjectMistake != null)
            {
                return Invalid(messageFor, subjectMistake, subject);
            }

            string bodyMistake = TemplateInput.FindBatchMistake(body.Text, fieldPrefix + "email body");
            if (bodyMistake != null)
            {
                return Invalid(messageFor, bodyMistake, body);
            }
            return ValidationOutcome.ValidResult;
        }

        // Shows the message the box belongs to, so the box can get the focus, and returns the problem.
        private static ValidationOutcome Invalid(RadioButton messageFor, string text, TextBox box)
        {
            messageFor.IsChecked = true;
            return ValidationOutcome.Invalid(text, box);
        }

        // Checks the inputs needed to send an email: the connection settings, recipients, and from address.
        private ValidationOutcome ValidateSendInputs()
        {
            ValidationOutcome connection = GetSelectedSendMethod() == EmailSendMethod.Microsoft365
                ? ValidateMicrosoft365Inputs()
                : ValidateSmtpInputs();
            if (!connection.IsValid)
            {
                return connection;
            }

            if (string.IsNullOrWhiteSpace(Recipients.Text) || !EmailInput.IsValidRecipients(Recipients.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter at least one valid recipient email address for receiving notifications, such as alerts@example.com.{Environment.NewLine}{Environment.NewLine}"
                    + "Multiple addresses should be separated by commas (,) or semicolons (;).",
                    Recipients);
            }

            if (!EmailInput.IsValidAddress(FromAddress.Text))
            {
                return ValidationOutcome.Invalid("Please enter a valid 'from' email address to use when sending notifications, such as tcptrigger@example.com.", FromAddress);
            }

            return ValidationOutcome.ValidResult;
        }

        private ValidationOutcome ValidateSmtpInputs()
        {
            if (string.IsNullOrWhiteSpace(Server.Text))
            {
                return ValidationOutcome.Invalid("Please enter an SMTP server address for sending notifications.", Server);
            }

            if (!PortList.IsValidServerPort(Port.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter a valid port number.{Environment.NewLine}{Environment.NewLine}"
                    + "Usually 25, 587 (STARTTLS), or 465 (SSL/TLS).",
                    Port);
            }

            return ValidationOutcome.ValidResult;
        }

        // The tenant ID can be a GUID or a domain, such as contoso.onmicrosoft.com, so it's only checked
        // for being filled in. The client ID is always a GUID.
        private ValidationOutcome ValidateMicrosoft365Inputs()
        {
            if (string.IsNullOrWhiteSpace(TenantId.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter the tenant ID of your Microsoft 365 organization.{Environment.NewLine}{Environment.NewLine}"
                    + "It's shown as Directory (tenant) ID on the app registration's overview page in Microsoft Entra.",
                    TenantId);
            }

            if (!Guid.TryParse(ClientId.Text.Trim(), out _))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter a valid client ID.{Environment.NewLine}{Environment.NewLine}"
                    + "It's shown as Application (client) ID on the app registration's overview page in Microsoft Entra.",
                    ClientId);
            }

            if (GetSelectedAuthMethod() == EmailAuthMethod.Certificate)
            {
                return ValidateCertificateInputs();
            }

            if (string.IsNullOrWhiteSpace(ClientSecret.Password))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter the client secret.{Environment.NewLine}{Environment.NewLine}"
                    + "Use the secret's Value from Certificates & secrets in Microsoft Entra, not its Secret ID.",
                    ClientSecret);
            }

            // The expiry date is optional. If it's set, it must be a real date. While the notification is
            // enabled, it must also be after today. A disabled notification never sends, so its date can be past.
            if (ClientSecretExpires.Text.Trim().Length > 0)
            {
                if (!EmailInput.TryParseDate(ClientSecretExpires.Text, out DateTime expires))
                {
                    return ValidationOutcome.Invalid(
                        $"Please enter the date the client secret expires as yyyy-mm-dd, such as 2028-11-23.{Environment.NewLine}{Environment.NewLine}"
                        + "It's shown as Expires in Certificates & secrets in Microsoft Entra. Leave it empty to skip reminders.",
                        ClientSecretExpires);
                }
                if (EnabledState.IsChecked == true && expires <= DateTime.Today)
                {
                    return ValidationOutcome.Invalid(
                        $"The client secret's expiry date must be after today.{Environment.NewLine}{Environment.NewLine}"
                        + "If the secret has expired, create a new one in Microsoft Entra and enter its expiry date. Leave it empty to skip reminders.",
                        ClientSecretExpires);
                }
            }

            return ValidationOutcome.ValidResult;
        }

        // A certificate must be selected. While the notification is enabled, it must also be in the store. A disabled
        // notification never sends, so it can keep a certificate that isn't on this computer.
        private ValidationOutcome ValidateCertificateInputs()
        {
            if (CertificateList.SelectedItem == null)
            {
                return ValidationOutcome.Invalid(
                    $"Please choose the certificate to sign in with.{Environment.NewLine}{Environment.NewLine}"
                    + "It must be in Local Computer > Personal, with its private key. After importing or creating one, select Refresh.",
                    CertificateList);
            }

            if (EnabledState.IsChecked == true && CertificateList.SelectedItem == _certificateNotFound)
            {
                return ValidationOutcome.Invalid(
                    $"The selected certificate isn't in Local Computer > Personal on this computer.{Environment.NewLine}{Environment.NewLine}"
                    + "Import it with its private key, then select Refresh. Or choose another certificate.",
                    CertificateList);
            }

            return ValidationOutcome.ValidResult;
        }
    }
}
