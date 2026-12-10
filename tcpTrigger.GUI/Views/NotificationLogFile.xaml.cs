using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Validation;

namespace tcpTrigger.GUI.Views
{
    public partial class NotificationLogFile : UserControl, INotificationHandler
    {
        public NotificationLogFile()
        {
            InitializeComponent();
            DataContext = new Models.NotificationLogFile { IsEnabled = true };
        }

        public NotificationLogFile(Models.NotificationLogFile notification)
        {
            InitializeComponent();
            DataContext = notification;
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
            // The bindings are explicit, so copy the inputs now.
            EnabledState.GetBindingExpression(CheckBox.IsCheckedProperty)?.UpdateSource();
            FriendlyName.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            Path.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();

            // ValidateInputs has already checked that these are valid numbers.
            Models.NotificationLogFile notification = (Models.NotificationLogFile)DataContext;
            if (int.TryParse(MaxSizeMB.Text, out int maxSize))
            {
                notification.MaxSizeMB = maxSize;
            }
            if (int.TryParse(Rotations.Text, out int rotations))
            {
                notification.Rotations = rotations;
            }
        }

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            // A save dialog refuses folders the GUI can't write to. The service does the writing,
            // so an open dialog is used instead. The file doesn't need to exist yet.
            OpenFileDialog dialog = new OpenFileDialog
            {
                Title = "Choose a log file",
                FileName = "tcpTrigger.log",
                Filter = "Log files (*.log)|*.log|Text files (*.txt)|*.txt|All files (*.*)|*.*",
                CheckFileExists = false,
                InitialDirectory = ConfigPaths.ProgramDataFolder
            };

            // A path already entered takes priority.
            try
            {
                string currentPath = Path.Text.Trim();
                if (currentPath.Length > 0)
                {
                    string currentFolder = System.IO.Path.GetDirectoryName(currentPath);
                    if (!string.IsNullOrEmpty(currentFolder))
                    {
                        dialog.InitialDirectory = currentFolder;
                    }
                    dialog.FileName = System.IO.Path.GetFileName(currentPath);
                }
            }
            catch (ArgumentException)
            {
                // The current path isn't valid. Start from the tcpTrigger folder instead.
            }

            if (dialog.ShowDialog(Window.GetWindow(this)) == true)
            {
                Path.Text = dialog.FileName;
            }
        }

        // Opens the log file's folder in File Explorer.
        private void OpenFolder_Click(object sender, RoutedEventArgs e)
        {
            EditorWindow window = (EditorWindow)Window.GetWindow(this);
            string path = Path.Text.Trim();
            if (!PathInput.IsValidFilePath(path))
            {
                window.ShowMessage("No folder to open", "Enter a valid path to the log file first.");
                return;
            }

            string folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
            try
            {
                if (System.IO.Directory.Exists(folder))
                {
                    Process.Start(folder);
                }
                else
                {
                    // The service doesn't create folders, so the log can't be written until this one exists.
                    window.ShowMessage(
                        "Folder not found",
                        $"This folder doesn't exist yet:{Environment.NewLine}{folder}{Environment.NewLine}{Environment.NewLine}"
                        + "Create it so the tcpTrigger service can write the log file there.");
                }
            }
            catch (Exception ex)
            {
                window.ShowMessage("Unable to open the folder", ex.Message);
            }
        }

        public ValidationOutcome ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(FriendlyName.Text))
            {
                return ValidationOutcome.Invalid("Please enter a notification name.", FriendlyName);
            }

            if (!PathInput.IsValidFilePath(Path.Text))
            {
                return ValidationOutcome.Invalid("Please enter a valid path name.", Path);
            }

            if (!LogFileInput.IsValidMaxSize(MaxSizeMB.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter the log file's maximum size, between {LogFileInput.MinSizeMB} and {LogFileInput.MaxSizeMBLimit} MB.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is {Models.NotificationLogFile.DefaultMaxSizeMB} MB.",
                    MaxSizeMB);
            }

            if (!LogFileInput.IsValidRotations(Rotations.Text))
            {
                return ValidationOutcome.Invalid(
                    $"Please enter how many older copies to keep, between {LogFileInput.MinRotations} and {LogFileInput.MaxRotations}.{Environment.NewLine}{Environment.NewLine}"
                    + $"The default is {Models.NotificationLogFile.DefaultRotations}.",
                    Rotations);
            }

            return ValidationOutcome.ValidResult;
        }
    }
}
