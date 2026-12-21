using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Interop;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Services;
using tcpTrigger.GUI.Validation;
using tcpTrigger.GUI.Views.Dialogs;

namespace tcpTrigger.GUI.Views
{
    public partial class SettingsWindow : Window
    {
        private enum SaveOutcome
        {
            Saved,          // Saved. A running service reloaded it.
            ReloadFailed,   // Saved, but the service could not apply it.
            Failed          // Not saved. The user has already been shown why.
        }

        // Below this window width, the tabs show only their icons, which leaves more room for the tab's content.
        private const double CompactTabsWidth = 620;

        public static SettingsWindow Instance { get; private set; }

        // True from the first change until the changes are saved.
        public bool HasUnsavedChanges { get; private set; }

        private bool _isSaving;

        // True until the first save when there was no configuration file. That save
        // offers to start the service.
        private bool _isFirstSave;

        // Set by Failed() during a save. Shown to the user once the save is done.
        private string _saveFailureReason;

        // Set during a save: the warnings the service wrote while applying the saved settings. Shown to the user once
        // the save is done.
        private List<string> _configWarnings = new List<string>();

        // Set by CloseForAppExit. The app exits when this window closes.
        private bool _exitAppWhenClosed;

        private readonly ServiceConfig _config;
        private readonly string _configPath;

        // Loads, saves, and starts the service with administrator rights. Null if this process can change the
        // configuration file itself. Disposed when this window closes, which ends the helper.
        private readonly SettingsHelperClient _helper;
        private readonly SettingsDetect _settingsDetect;
        private readonly SettingsNotify _settingsNotify;
        private readonly SettingsIgnore _settingsIgnore;
        private readonly SettingsStatus _settingsStatus;

        // `config` is edited in place. SaveAsync writes it to `configPath`, through `helper` if there is one.
        // `isNewConfig` is true if there's no configuration file yet.
        internal SettingsWindow(ServiceConfig config, string configPath, bool isNewConfig, SettingsHelperClient helper)
        {
            InitializeComponent();

            _config = config;
            _configPath = configPath;
            _helper = helper;

            _settingsDetect = new SettingsDetect(config);
            _settingsNotify = new SettingsNotify(config, () => _settingsDetect.IsNamePoisoningChecked);
            _settingsIgnore = new SettingsIgnore(config);
            _settingsStatus = new SettingsStatus(needsUacPrompt: ServiceControlNeedsUacPrompt());

            DetectContent.Content = _settingsDetect;
            NotifyContent.Content = _settingsNotify;
            IgnoreContent.Content = _settingsIgnore;
            StatusContent.Content = _settingsStatus;

            _settingsDetect.Changed += Settings_Changed;
            _settingsNotify.Changed += Settings_Changed;
            _settingsIgnore.Changed += Settings_Changed;

            // With no configuration file, the settings shown haven't been saved anywhere yet.
            if (isNewConfig)
            {
                _isFirstSave = true;
                MarkUnsavedChanges();
            }

            // Legacy port lists became ignore rules when the file was read. Saving writes them.
            if (config.HasConvertedPortLists)
            {
                MarkUnsavedChanges();
            }

            Instance = this;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            WindowInterop.UseDarkTitleBar(new WindowInteropHelper(this).Handle,
                ((SolidColorBrush)FindResource("Window.Background")).Color,
                ((SolidColorBrush)FindResource("Window.Static.Border")).Color);
        }

        private void Settings_Changed(object sender, EventArgs e)
        {
            MarkUnsavedChanges();
        }

        private void MarkUnsavedChanges()
        {
            HasUnsavedChanges = true;
            SaveButton.IsEnabled = true;
            ShowUnsavedStatus();
        }

        private void Window_MouseDown(object sender, MouseButtonEventArgs e)
        {
            // DragMove throws if the button has already been released, which can happen
            // when the window was busy. Checking the button first avoids that crash.
            if (e.ChangedButton == MouseButton.Left && Mouse.LeftButton == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // Switches to the Status tab. Used by the main window's status bar.
        internal void ShowStatusTab()
        {
            Activate();
            TabStatus.IsSelected = true;
        }

        // Switches to the Ignore tab and opens the new rule editor, filled in from `draft`.
        // Used by the monitor's right-click menu.
        internal void CreateIgnoreRule(IgnoreRule draft)
        {
            Activate();
            TabIgnore.IsSelected = true;
            _settingsIgnore.CreateRule(draft);
        }

        // The tabs' style collapses their names while the tab control's Tag is "Compact".
        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            MyTabControl.Tag = ActualWidth < CompactTabsWidth ? "Compact" : null;
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            Instance = null;
            _helper?.Dispose();

            if (_exitAppWhenClosed)
            {
                Application.Current.Shutdown();
            }
        }

        // Called when the user exits the app. With unsaved changes, the "Save changes?" prompt
        // is shown, and the app finishes exiting once the user saves or chooses not to.
        // Cancelling, or a save that doesn't go through, keeps the app open.
        public void CloseForAppExit()
        {
            _exitAppWhenClosed = true;
            Close();
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_isSaving)
            {
                // Let the save finish first. Closing now could hide its result.
                e.Cancel = true;
                _exitAppWhenClosed = false;
            }
            else if (HasUnsavedChanges)
            {
                e.Cancel = true;
                ShowUnsavedChangesDialog();
            }
        }

        private void ShowUnsavedChangesDialog()
        {
            DialogUnsavedChanges dialog = new DialogUnsavedChanges();
            dialog.SaveClick += async (sender, e) =>
            {
                CloseOverlay();
                await SaveAsync();

                // Stay open if the save didn't happen, so the user can see why.
                if (HasUnsavedChanges)
                {
                    _exitAppWhenClosed = false;
                }
                else
                {
                    Close();
                }
            };
            dialog.DontSaveClick += (sender, e) =>
            {
                HasUnsavedChanges = false;
                Close();
            };
            dialog.CancelClick += (sender, e) =>
            {
                _exitAppWhenClosed = false;
                CloseOverlay();
            };
            ShowOverlay(dialog);
        }

        // Shows a message in the dialog overlay. The task completes when the user closes it,
        // so callers can wait before doing anything else, such as closing the window.
        // `focusAfterClose` is the input to focus afterward, such as the one an error is about.
        // Also used by the Settings pages, such as the Status tab.
        internal Task ShowMessageAsync(string title, string message, Control focusAfterClose = null)
        {
            TaskCompletionSource<bool> closed = new TaskCompletionSource<bool>();
            DialogMessage dialog = new DialogMessage(title, message);
            dialog.ConfirmClick += (sender, e) =>
            {
                CloseOverlay();
                focusAfterClose?.Focus();
                closed.SetResult(true);
            };
            ShowOverlay(dialog);
            return closed.Task;
        }

        private void ShowOverlay(UserControl dialog)
        {
            DialogOverlay.Content = dialog;
            DialogOverlay.Visibility = Visibility.Visible;
        }

        private void CloseOverlay()
        {
            DialogOverlay.Content = null;
            DialogOverlay.Visibility = Visibility.Collapsed;
        }

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            await SaveAsync();
        }

        // Validates, saves, and reloads, then shows the result. The task completes once the
        // user closes any error message. HasUnsavedChanges stays true if nothing was saved.
        private async Task SaveAsync()
        {
            // Check and apply the Detect settings. Notifications and ignore rules are validated in their
            // editors, before they're added to the configuration.
            ValidationOutcome detectValidation = _settingsDetect.ValidateInputs();
            if (!detectValidation.IsValid)
            {
                MyTabControl.SelectedItem = TabDetect;
                await ShowMessageAsync("Unable to save settings", detectValidation.Message, detectValidation.AssociatedControl);
                return;
            }

            // An editor only sees its own notification, so log files shared between notifications are checked here.
            string sharedLogFile = FindSharedLogFile();
            if (sharedLogFile != null)
            {
                MyTabControl.SelectedItem = TabNotify;
                await ShowMessageAsync("Unable to save settings", sharedLogFile);
                return;
            }
            _settingsDetect.UpdateSettings();

            // Lock the button and the pages while saving, so a second click can't start another
            // save and an edit made during the save isn't marked as saved along with it.
            _isSaving = true;
            SaveButton.IsEnabled = false;
            MyTabControl.IsEnabled = false;
            SetSaveStatus("Saving...", isWarning: false);
            SaveOutcome outcome;
            try
            {
                outcome = await SaveAndReloadAsync();
            }
            finally
            {
                _isSaving = false;
                SaveButton.IsEnabled = true;
                MyTabControl.IsEnabled = true;
            }

            // Once the file is written, there's nothing left to save, even if the reload failed.
            if (outcome == SaveOutcome.Saved || outcome == SaveOutcome.ReloadFailed)
            {
                HasUnsavedChanges = false;
                SaveButton.IsEnabled = false;

                // Imported rules are saved now, so their Imported badges go away.
                foreach (IgnoreRule rule in _config.IgnoreRules)
                {
                    rule.IsImported = false;
                }
            }

            await ShowSaveOutcomeAsync(outcome);

            // The first save on a new installation creates the settings file, which the
            // service needs before it can start. Offer to start it now.
            if (_isFirstSave && outcome == SaveOutcome.Saved)
            {
                _isFirstSave = false;
                if (IsServiceStopped())
                {
                    await OfferToStartServiceAsync();
                }
            }
        }

        // Returns a message naming two enabled log file notifications that write to the same file, or null if each has
        // its own file. Paths are compared in full, ignoring letter case.
        private string FindSharedLogFile()
        {
            Dictionary<string, Models.NotificationLogFile> logFilesByPath =
                new Dictionary<string, Models.NotificationLogFile>(StringComparer.OrdinalIgnoreCase);
            foreach (Notification notification in _config.Notifications)
            {
                if (!(notification is Models.NotificationLogFile logFile) || !logFile.IsEnabled
                    || !PathInput.IsValidFilePath(logFile.Path))
                {
                    continue;
                }

                string fullPath = Path.GetFullPath(logFile.Path);
                if (logFilesByPath.TryGetValue(fullPath, out Models.NotificationLogFile first))
                {
                    return $"'{first.Name}' and '{logFile.Name}' both write to {logFile.Path}.{Environment.NewLine}{Environment.NewLine}"
                        + "Each log file notification needs its own file.";
                }
                logFilesByPath.Add(fullPath, logFile);
            }
            return null;
        }

        private async Task OfferToStartServiceAsync()
        {
            string time = DateTime.Now.ToShortTimeString();
            TaskCompletionSource<bool> answered = new TaskCompletionSource<bool>();
            DialogStartService dialog = new DialogStartService(needsUacPrompt: ServiceControlNeedsUacPrompt());
            dialog.StartClick += (sender, e) => answered.SetResult(true);
            dialog.NotNowClick += (sender, e) => answered.SetResult(false);
            ShowOverlay(dialog);
            bool start = await answered.Task;
            CloseOverlay();
            if (!start)
            {
                return;
            }

            // Counts as part of the save, so the window can't close before the result shows.
            _isSaving = true;
            SetSaveStatus("Starting the service...", isWarning: false);
            long? newestRecordId;
            string error;
            try
            {
                // Noted before starting, to find the warnings the service writes while it applies the settings.
                newestRecordId = await Task.Run(() => TcpTriggerService.GetNewestRecordId());
                error = await StartServiceAsync();
            }
            finally
            {
                _isSaving = false;
            }

            if (error != null)
            {
                SetSaveStatus($"Saved at {time}. The service didn't start.", isWarning: true);
                await ShowMessageAsync("Unable to start the service", error);
            }
            else if (IsServiceRunning())
            {
                // The service applies its settings before it reports that it's running, so its warnings are already logged.
                List<string> warnings = newestRecordId == null
                    ? new List<string>()
                    : await Task.Run(() => TcpTriggerService.GetConfigurationWarnings(newestRecordId.Value));
                if (warnings.Count > 0)
                {
                    SetSaveStatus($"Saved at {time}. Some settings weren't applied.", isWarning: true);
                    await ShowConfigWarningsAsync(warnings);
                }
                else
                {
                    SetSaveStatus($"Saved at {time}. The service is running.", isWarning: false);
                }
            }
            else
            {
                // The UAC prompt was declined.
                SetSaveStatus($"Saved at {time}. Changes apply when the service starts.", isWarning: false);
            }
        }

        // True if starting or stopping the service shows a UAC prompt: there's no settings helper, and this user can't
        // control the service.
        private bool ServiceControlNeedsUacPrompt()
        {
            return _helper == null && !TcpTriggerService.CanControl();
        }

        // Starts the service, through the settings helper if there is one, so there's no extra UAC prompt.
        // Returns null if it started or the UAC prompt was declined, otherwise why it didn't start.
        internal Task<string> StartServiceAsync()
        {
            return _helper != null ? Task.Run(() => _helper.StartService()) : ElevatedServiceControl.StartAsync();
        }

        // Stops the service, the same way as StartServiceAsync.
        internal Task<string> StopServiceAsync()
        {
            return _helper != null ? Task.Run(() => _helper.StopService()) : ElevatedServiceControl.StopAsync();
        }

        // Creates a certificate for Microsoft 365 sign-in with `serialNumber`, which needs administrator rights:
        // through the settings helper if there is one, directly if this GUI is elevated, or else in an elevated copy,
        // which shows a UAC prompt. Returns whether it was created, and if it wasn't, why, or null if the prompt was
        // declined.
        internal async Task<(bool Created, string Error)> CreateCertificateAsync(
            string name, int years, string serialNumber)
        {
            try
            {
                if (_helper != null)
                {
                    await Task.Run(() => _helper.CreateCertificate(name, years, serialNumber));
                    return (true, null);
                }
                if (Program.IsElevated())
                {
                    await Task.Run(() => CertificateCreator.Create(name, years, serialNumber));
                    return (true, null);
                }

                string arguments = CertificateCreator.BuildArguments(name, years, serialNumber);
                ElevatedResult result = await Task.Run(() => ElevatedCommand.Run(arguments));
                switch (result)
                {
                    case ElevatedResult.Succeeded:
                        return (true, null);
                    case ElevatedResult.Cancelled:
                        return (false, null);
                    case ElevatedResult.NotElevated:
                        return (false, "Windows didn't give the command administrator rights.");
                    case ElevatedResult.TimedOut:
                        return (false, "Creating the certificate didn't finish in time. Select Refresh in a moment to check for it.");
                    default:
                        return (false, "The certificate couldn't be created.");
                }
            }
            catch (Exception ex)
            {
                return (false, ex.Message);
            }
        }

        // Has the service send a certificate test email, through the settings helper if there is one. Returns whether
        // it was sent, and the message to show. Throws IOException if the helper stopped.
        internal Task<(bool Sent, string Message)> SendTestEmailAsync(TestEmailFile test)
        {
            return _helper != null
                ? Task.Run(() => _helper.SendTestEmail(test))
                : Task.Run(() => TcpTriggerService.SendTestEmail(test));
        }

        // Saves the configuration, then tells the service to reload it.
        private async Task<SaveOutcome> SaveAndReloadAsync()
        {
            // Noted before saving, to find the warnings the service writes while it applies the new settings.
            long? newestRecordId = await Task.Run(() => TcpTriggerService.GetNewestRecordId());

            SaveOutcome outcome = _helper != null ? await SaveThroughHelperAsync() : await SaveDirectlyAsync();
            _configWarnings = outcome == SaveOutcome.Saved && newestRecordId != null
                ? await Task.Run(() => TcpTriggerService.GetConfigurationWarnings(newestRecordId.Value))
                : new List<string>();
            return outcome;
        }

        // Saves the configuration file from this process, and tells the service to reload it.
        private async Task<SaveOutcome> SaveDirectlyAsync()
        {
            try
            {
                ConfigWriter.Save(_config, _configPath);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                return Failed(ex.Message);
            }

            bool reloaded = await Task.Run(() => TcpTriggerService.Reload());
            return reloaded ? SaveOutcome.Saved : SaveOutcome.ReloadFailed;
        }

        // Has the settings helper save the configuration and tell the service to reload it.
        private async Task<SaveOutcome> SaveThroughHelperAsync()
        {
            byte[] contents = ConfigWriter.ToBytes(_config);
            try
            {
                bool reloaded = await Task.Run(() => _helper.SaveConfig(contents));
                return reloaded ? SaveOutcome.Saved : SaveOutcome.ReloadFailed;
            }
            catch (IOException ex)
            {
                return Failed(ex.Message);
            }
        }

        // Records why the save failed, for ShowSaveOutcomeAsync to show once saving is done.
        private SaveOutcome Failed(string reason)
        {
            _saveFailureReason = reason;
            return SaveOutcome.Failed;
        }

        // Shows the result in the footer. Failures also show a message, and the task completes
        // once the user closes it.
        private async Task ShowSaveOutcomeAsync(SaveOutcome outcome)
        {
            string time = DateTime.Now.ToShortTimeString();
            switch (outcome)
            {
                case SaveOutcome.Saved:
                    if (_configWarnings.Count > 0)
                    {
                        SetSaveStatus($"Saved at {time}. Some settings weren't applied.", isWarning: true);
                        await ShowConfigWarningsAsync(_configWarnings);
                    }
                    else
                    {
                        SetSaveStatus(IsServiceRunning()
                            ? $"Saved and applied at {time}."
                            : $"Saved at {time}. Changes apply when the service starts.",
                            isWarning: false);
                    }
                    break;
                case SaveOutcome.ReloadFailed:
                    SetSaveStatus($"Saved at {time}, but the service could not apply the changes.", isWarning: true);
                    await ShowMessageAsync(
                        "Settings saved",
                        $"Settings were saved, but the tcpTrigger service could not apply them.{Environment.NewLine}{Environment.NewLine}"
                        + "Check the Status tab and the tcpTrigger event log for details.");
                    break;
                case SaveOutcome.Failed:
                    SetSaveStatus("Not saved.", isWarning: true);
                    await ShowMessageAsync("Unable to save settings", _saveFailureReason);
                    break;
            }
        }

        // Shows the warnings the service wrote while applying the saved settings. The task completes once the user
        // closes the message.
        private Task ShowConfigWarningsAsync(List<string> warnings)
        {
            return ShowMessageAsync(
                "Some settings weren't applied",
                "Your settings were saved, but the tcpTrigger service couldn't use some of them:"
                + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine + Environment.NewLine, warnings));
        }

        private void SetSaveStatus(string text, bool isWarning)
        {
            SaveStatus.Text = text;
            SaveStatus.Foreground = (Brush)FindResource(isWarning ? "SaveStatus.Warning" : "SaveStatus.Normal");
            UnsavedDot.Visibility = Visibility.Collapsed;
        }

        // Shows "Unsaved changes", made to stand out more than the other messages.
        private void ShowUnsavedStatus()
        {
            SaveStatus.Text = "Unsaved changes";
            SaveStatus.Foreground = (Brush)FindResource("SaveStatus.Unsaved");
            UnsavedDot.Visibility = Visibility.Visible;
        }

        private static bool IsServiceRunning()
        {
            try
            {
                return TcpTriggerService.GetStatus() == ServiceControllerStatus.Running;
            }
            catch
            {
                return false;
            }
        }

        // False if the service is in any other state, or isn't installed.
        private static bool IsServiceStopped()
        {
            try
            {
                return TcpTriggerService.GetStatus() == ServiceControllerStatus.Stopped;
            }
            catch
            {
                return false;
            }
        }
    }
}
