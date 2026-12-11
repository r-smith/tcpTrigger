using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using tcpTrigger.GUI.Services;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Views.Dialogs
{
    // Asks for a new certificate's name, how long it's valid for, and where to save its .cer, shown in a window's
    // dialog overlay. The editor creates the certificate when Create is selected.
    public partial class DialogCreateCertificate : UserControl
    {
        public event EventHandler CreateClick;
        public event EventHandler CancelClick;

        private const int DefaultYears = 2;

        // The .cer path follows the name, until it's changed by typing or with Browse.
        private bool _isPathFollowingName = true;
        private bool _isSettingPath;

        public DialogCreateCertificate()
        {
            InitializeComponent();
            foreach (int years in CertificateCreator.ValidYears)
            {
                string text = years == 1 ? "1 year" : $"{years} years";
                ValidFor.Items.Add(new ComboBoxItem { Content = text, Tag = years });
            }
            ValidFor.SelectedIndex = Array.IndexOf(CertificateCreator.ValidYears, DefaultYears);
            CertificateName.Text = CertificateCreator.DefaultName;

            // Move keyboard focus into the dialog, away from the inputs behind it.
            Loaded += (sender, e) =>
            {
                CertificateName.Focus();
                CertificateName.SelectAll();
            };
        }

        public string NameText => CertificateName.Text.Trim();
        public int Years => (int)((ComboBoxItem)ValidFor.SelectedItem).Tag;
        public string PathText => CerPath.Text.Trim();

        // Locks the dialog while the certificate is being created, which can wait on a UAC prompt.
        public void SetBusy(bool isBusy)
        {
            Fields.IsEnabled = !isBusy;
            CreateButton.IsEnabled = !isBusy;
            CancelButton.IsEnabled = !isBusy;
            CreateButton.Content = isBusy ? "Creating..." : "_Create";
        }

        // Shows why the certificate wasn't created. The dialog stays open, so it can be tried again.
        public void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void CertificateName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_isPathFollowingName)
            {
                SetPath(GetDefaultPath(CertificateName.Text));
            }
        }

        private void CerPath_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (!_isSettingPath)
            {
                _isPathFollowingName = false;
            }
        }

        private void SetPath(string path)
        {
            _isSettingPath = true;
            CerPath.Text = path;
            _isSettingPath = false;
        }

        // The desktop, with the name as the file name, leaving out characters a file name can't have.
        private static string GetDefaultPath(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string fileName = new string(name.Trim().Where(c => !invalid.Contains(c)).ToArray());
            if (fileName.Length == 0)
            {
                fileName = "certificate";
            }
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            return Path.Combine(desktop, fileName + ".cer");
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            SaveFileDialog dialog = new SaveFileDialog
            {
                Filter = "Certificate (*.cer)|*.cer",
                DefaultExt = ".cer"
            };
            if (PathInput.IsValidFilePath(PathText))
            {
                dialog.FileName = Path.GetFileName(PathText);
                dialog.InitialDirectory = Path.GetDirectoryName(PathText);
            }

            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                _isPathFollowingName = false;
                SetPath(dialog.FileName);
            }
        }

        private void Create_Click(object sender, RoutedEventArgs e)
        {
            string error = Validate();
            if (error != null)
            {
                ShowError(error);
                return;
            }
            ErrorText.Visibility = Visibility.Collapsed;
            CreateClick?.Invoke(this, EventArgs.Empty);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelClick?.Invoke(this, EventArgs.Empty);
        }

        // Returns why the fields can't be used, or null if they can.
        private string Validate()
        {
            if (NameText.Length == 0)
            {
                CertificateName.Focus();
                return "Please enter a name for the certificate.";
            }
            if (!PathInput.IsValidFilePath(PathText))
            {
                CerPath.Focus();
                return "Please enter a valid path for the .cer file.";
            }
            if (!Directory.Exists(Path.GetDirectoryName(PathText)))
            {
                CerPath.Focus();
                return "The folder for the .cer file doesn't exist.";
            }
            return null;
        }
    }
}
