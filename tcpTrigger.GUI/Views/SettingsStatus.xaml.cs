using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using tcpTrigger.GUI.Models;
using tcpTrigger.GUI.Services;

namespace tcpTrigger.GUI.Views
{
    public partial class SettingsStatus : UserControl
    {
        private const string IconRunning = "icon.check-circle";
        private const string IconStopped = "ServiceStoppedIcon";
        private const string ButtonContentStartService = "Start";
        private const string ButtonContentStartingService = "Starting...";
        private const string ButtonContentStopService = "Stop";
        private const string ButtonContentStoppingService = "Stopping...";

        // The most events to show.
        private const int MaxEvents = 500;

        // Events the service writes when it starts, stops, stops because of an error, or fails to start.
        private const int ServiceStartingEventId = 1000;
        private const int ServiceStoppedEventId = 1001;
        private const int StartFailedEventId = 4000;
        private const int ServiceStoppedOnErrorEventId = 4001;

        private readonly DispatcherTimer _timer;
        private readonly ObservableCollection<StatusEvent> _events = new ObservableCollection<StatusEvent>();

        // The events the filter lets through. The list shows this view.
        private readonly ICollectionView _eventsView;

        // Reads and watches the events while this tab is on screen.
        private StatusLogWatcher _logWatcher;

        // True while the events are read.
        private bool _isLoading;

        // Why the events couldn't be read, or null.
        private string _loadError;

        // True while a start or stop is in progress.
        private bool _isBusy;

        // Whether the last check found the service running.
        private bool _isRunning;

        // The service's status from the last check, or null if it isn't installed or couldn't be checked.
        private ServiceControllerStatus? _serviceStatus;

        // Whether the last check found that the service isn't installed.
        private bool _isNotInstalled;

        // Whether starting or stopping the service shows a UAC prompt, so the button shows the shield icon.
        // Not needed with a settings helper, or if this user can control the service.
        private readonly bool _needsUacPrompt;

        public SettingsStatus(bool needsUacPrompt)
        {
            InitializeComponent();

            _needsUacPrompt = needsUacPrompt;
            ShieldIcon.Visibility = needsUacPrompt ? Visibility.Visible : Visibility.Collapsed;

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _timer.Tick += Timer_Tick;
            _eventsView = CollectionViewSource.GetDefaultView(_events);
            _eventsView.Filter = IsShownByFilter;
            EventList.ItemsSource = _eventsView;

            // Only poll the service and watch the events while this tab is on screen. The control is unloaded
            // when the user switches to another tab or closes the Settings window.
            Loaded += SettingsStatus_Loaded;
            Unloaded += SettingsStatus_Unloaded;
        }

        private void SettingsStatus_Loaded(object sender, RoutedEventArgs e)
        {
            CheckServiceStatus();
            _timer.Start();
            LoadEvents();
        }

        private void SettingsStatus_Unloaded(object sender, RoutedEventArgs e)
        {
            _timer.Stop();
            _logWatcher?.Dispose();
            _logWatcher = null;
        }

        // Reads the recent events, then keeps watching for new ones.
        private async void LoadEvents()
        {
            _events.Clear();
            _loadError = null;
            _isLoading = true;
            UpdateEventsMessage();
            UpdateSecondaryStatus();

            StatusLogWatcher watcher = new StatusLogWatcher();
            watcher.EventReceived += statusEvent => Dispatcher.BeginInvoke(new Action(() => AddNewEvent(watcher, statusEvent)));
            _logWatcher = watcher;

            List<StatusEvent> events = null;
            try
            {
                events = await Task.Run(() => watcher.Start(MaxEvents));
            }
            catch (Exception ex)
            {
                _loadError = $"The tcpTrigger event log couldn't be read.{Environment.NewLine}{Environment.NewLine}{ex.Message}";
            }

            // Skip the result if the tab was left while reading. A new read updates the tab itself.
            if (_logWatcher != watcher)
            {
                return;
            }

            // Events that arrived while reading are newer, so they're already at the top.
            if (events != null)
            {
                foreach (StatusEvent statusEvent in events)
                {
                    _events.Add(statusEvent);
                }
                TrimEvents();
            }
            _isLoading = false;
            UpdateEventsMessage();
            UpdateSecondaryStatus();
        }

        // Adds an event written while the tab is open, at the top.
        private void AddNewEvent(StatusLogWatcher watcher, StatusEvent statusEvent)
        {
            // Skip events from a watcher that's been replaced or stopped.
            if (_logWatcher != watcher)
            {
                return;
            }
            _events.Insert(0, statusEvent);
            TrimEvents();
            UpdateEventsMessage();
            UpdateSecondaryStatus();
        }

        // Keeps the list at MaxEvents, dropping the oldest.
        private void TrimEvents()
        {
            while (_events.Count > MaxEvents)
            {
                _events.RemoveAt(_events.Count - 1);
            }
        }

        // Clicking the open row's header closes it. Clicking another row opens that one instead, through the
        // list's own selection.
        private void RowHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            object statusEvent = ((FrameworkElement)sender).DataContext;
            if (EventList.SelectedItem == statusEvent)
            {
                EventList.SelectedItem = null;
                e.Handled = true;
            }
        }

        // Copies the event's title, event ID, time, and message.
        private async void CopyEvent_Click(object sender, RoutedEventArgs e)
        {
            Button button = (Button)sender;
            StatusEvent statusEvent = (StatusEvent)button.DataContext;
            string text = statusEvent.Title + Environment.NewLine
                + statusEvent.EventLabel + Environment.NewLine
                + statusEvent.LongTimestamp + Environment.NewLine
                + Environment.NewLine
                + statusEvent.Message;

            try
            {
                Clipboard.SetText(text);
            }
            catch (ExternalException)
            {
                // Another program has the clipboard open.
                SettingsWindow settingsWindow = (SettingsWindow)Window.GetWindow(this);
                await settingsWindow.ShowMessageAsync("Unable to copy", "The clipboard is being used by another program. Try again.");
                return;
            }

            // Show that it worked, then put the link back.
            button.Content = "Copied";
            await Task.Delay(1500);
            button.Content = "Copy";
        }

        // Shows the spinner while the events load, then a message if they couldn't be read or none are shown.
        private void UpdateEventsMessage()
        {
            EventsSpinner.Visibility = _isLoading ? Visibility.Visible : Visibility.Collapsed;

            string text = null;
            if (_loadError != null)
            {
                text = _loadError;
            }
            else if (!_isLoading && _eventsView.IsEmpty)
            {
                text = FilterWarnings.IsChecked == true ? "No warnings."
                    : FilterErrors.IsChecked == true ? "No errors."
                    : "No events yet.";
            }

            EventsMessage.Text = text;
            EventsMessage.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        }

        // Shows the chosen events: all of them, only warnings, or only errors.
        private void Filter_Checked(object sender, RoutedEventArgs e)
        {
            // Skip the check made while the form is created, before the list exists.
            if (_eventsView == null)
            {
                return;
            }
            _eventsView.Refresh();
            UpdateEventsMessage();
        }

        private bool IsShownByFilter(object item)
        {
            StatusEvent statusEvent = (StatusEvent)item;
            if (FilterWarnings.IsChecked == true)
            {
                return statusEvent.Level == StatusLevel.Warning;
            }
            if (FilterErrors.IsChecked == true)
            {
                return statusEvent.Level == StatusLevel.Error;
            }
            return true;
        }

        private void UpdateSecondaryStatus()
        {
            SecondaryStatus.Text = GetSecondaryStatusText();
        }

        // Returns the secondary status: when the service started and its errors and warnings since, when and why it
        // stopped, or why neither is known.
        private string GetSecondaryStatusText()
        {
            if (_isNotInstalled)
            {
                return "Install tcpTrigger to start monitoring.";
            }
            if (_serviceStatus == null)
            {
                return "The service's status couldn't be checked.";
            }
            if (_serviceStatus != ServiceControllerStatus.Running && _serviceStatus != ServiceControllerStatus.Stopped)
            {
                return "Waiting for the service...";
            }
            if (_isLoading)
            {
                return "Reading recent events...";
            }
            if (_loadError != null)
            {
                return "Recent events couldn't be read.";
            }
            return _serviceStatus == ServiceControllerStatus.Running ? GetRunningText() : GetStoppedText();
        }

        // Such as "Started today at 1:01 PM. 1 error and 2 warnings since then."
        private string GetRunningText()
        {
            // The events are newest first, so count until the newest start.
            int errors = 0;
            int warnings = 0;
            foreach (StatusEvent statusEvent in _events)
            {
                if (statusEvent.IsWindowsEvent)
                {
                    continue;
                }
                if (statusEvent.EventId == ServiceStartingEventId)
                {
                    return $"Started {GetSinceText(statusEvent.Timestamp)}. {GetCountText(errors, warnings)} since then.";
                }
                if (statusEvent.Level == StatusLevel.Error)
                {
                    errors++;
                }
                else if (statusEvent.Level == StatusLevel.Warning)
                {
                    warnings++;
                }
            }
            return "Started before the oldest event shown.";
        }

        // Such as "Stopped today at 3:10 PM." or "Stopped because of an error today at 3:10 PM."
        private string GetStoppedText()
        {
            // The events are newest first, so the first start or stop event is the latest.
            foreach (StatusEvent statusEvent in _events)
            {
                if (statusEvent.IsWindowsEvent)
                {
                    continue;
                }
                string since = GetSinceText(statusEvent.Timestamp);
                switch (statusEvent.EventId)
                {
                    case ServiceStoppedEventId:
                        return $"Stopped {since}.";
                    case ServiceStoppedOnErrorEventId:
                        return $"Stopped because of an error {since}.";
                    case StartFailedEventId:
                        return $"Failed to start {since}.";
                    case ServiceStartingEventId:
                        // It started after its last stop event, so it stopped without writing one.
                        return "Stopped without logging why.";
                }
            }
            return "No recent start or stop events.";
        }

        // Such as "today at 1:01 PM", "yesterday at 1:01 PM", "Dec 1 at 1:01 PM", or "Dec 1, 2025".
        private static string GetSinceText(DateTime time)
        {
            DateTime today = DateTime.Today;
            if (time.Date == today)
            {
                return "today at " + time.ToString("t");
            }
            if (time.Date == today.AddDays(-1))
            {
                return "yesterday at " + time.ToString("t");
            }
            if (time.Year == today.Year)
            {
                return time.ToString("MMM d") + " at " + time.ToString("t");
            }
            return time.ToString("MMM d, yyyy");
        }

        // Such as "No errors or warnings", "1 error and 2 warnings", or "3 warnings".
        private static string GetCountText(int errors, int warnings)
        {
            if (errors == 0 && warnings == 0)
            {
                return "No errors or warnings";
            }
            if (warnings == 0)
            {
                return GetCount(errors, "error");
            }
            if (errors == 0)
            {
                return GetCount(warnings, "warning");
            }
            return GetCount(errors, "error") + " and " + GetCount(warnings, "warning");
        }

        // Such as "1 error" or "2 errors".
        private static string GetCount(int count, string word)
        {
            return count == 1 ? $"1 {word}" : $"{count} {word}s";
        }

        private void Timer_Tick(object sender, EventArgs e)
        {
            CheckServiceStatus();
        }

        private void CheckServiceStatus()
        {
            if (_isBusy)
            {
                return;
            }

            try
            {
                ServiceControllerStatus status = TcpTriggerService.GetStatus();
                _serviceStatus = status;
                _isNotInstalled = false;
                _isRunning = status == ServiceControllerStatus.Running;
                ServiceStatus.Text = GetStatusText(status);

                switch (status)
                {
                    case ServiceControllerStatus.Running:
                        ServiceControlButtonText.Text = ButtonContentStopService;
                        ServiceControl.IsEnabled = true;
                        StatusImage.Source = (DrawingImage)FindResource(IconRunning);
                        break;
                    case ServiceControllerStatus.Stopped:
                        ServiceControlButtonText.Text = ButtonContentStartService;
                        ServiceControl.IsEnabled = true;
                        StatusImage.Source = (DrawingImage)FindResource(IconStopped);
                        break;
                    default:
                        ServiceControlButtonText.Text = ButtonContentStartService;
                        ServiceControl.IsEnabled = false;
                        StatusImage.Source = (DrawingImage)FindResource(IconStopped);
                        break;
                }
            }
            catch (InvalidOperationException)
            {
                _serviceStatus = null;
                _isNotInstalled = true;
                _isRunning = false;
                ServiceStatus.Text = "not installed";
                ServiceControlButtonText.Text = ButtonContentStartService;
                ServiceControl.IsEnabled = false;
                StatusImage.Source = (DrawingImage)FindResource(IconStopped);
            }
            catch
            {
                _serviceStatus = null;
                _isNotInstalled = false;
                _isRunning = false;
                ServiceStatus.Text = "unavailable";
                ServiceControlButtonText.Text = ButtonContentStartService;
                ServiceControl.IsEnabled = false;
                StatusImage.Source = (DrawingImage)FindResource(IconStopped);
            }

            // The secondary status depends on whether the service is running.
            UpdateSecondaryStatus();
        }

        private async void ServiceControl_Click(object sender, RoutedEventArgs e)
        {
            SettingsWindow settingsWindow = (SettingsWindow)Window.GetWindow(this);
            _isBusy = true;
            ServiceControl.IsEnabled = false;
            ShieldIcon.Visibility = Visibility.Collapsed;
            Spinner.Visibility = Visibility.Visible;

            string action;
            string error;
            if (_isRunning)
            {
                action = "stop";
                ServiceControlButtonText.Text = ButtonContentStoppingService;
                error = await settingsWindow.StopServiceAsync();
            }
            else
            {
                action = "start";
                ServiceControlButtonText.Text = ButtonContentStartingService;
                error = await settingsWindow.StartServiceAsync();
            }

            _isBusy = false;
            Spinner.Visibility = Visibility.Collapsed;
            if (_needsUacPrompt)
            {
                ShieldIcon.Visibility = Visibility.Visible;
            }
            ServiceControl.IsEnabled = true;
            CheckServiceStatus();

            if (error != null)
            {
                // Shown in the Settings window's dialog overlay.
                await settingsWindow.ShowMessageAsync($"Unable to {action} the service", error);
            }
        }

        // Finishes the sentence "The tcpTrigger service is currently ...".
        private static string GetStatusText(ServiceControllerStatus status)
        {
            switch (status)
            {
                case ServiceControllerStatus.Running:
                    return "running";
                case ServiceControllerStatus.Stopped:
                    return "stopped";
                case ServiceControllerStatus.StartPending:
                    return "starting";
                case ServiceControllerStatus.StopPending:
                    return "stopping";
                case ServiceControllerStatus.Paused:
                    return "paused";
                case ServiceControllerStatus.PausePending:
                    return "pausing";
                case ServiceControllerStatus.ContinuePending:
                    return "resuming";
                default:
                    return status.ToString().ToLower();
            }
        }

        // Opens Event Viewer at the tcpTrigger/Operational log.
        private async void OpenEventViewer_Click(object sender, RoutedEventArgs e)
        {
            // Event Viewer is slow to open, since it reads every log first.
            await OpenToolAsync((Button)sender, System.IO.Path.Combine(Environment.SystemDirectory, "eventvwr.exe"), "/c:tcpTrigger/Operational", 7000);
        }

        private async void OpenServices_Click(object sender, RoutedEventArgs e)
        {
            await OpenToolAsync((Button)sender, System.IO.Path.Combine(Environment.SystemDirectory, "services.msc"), string.Empty, 3000);
        }

        // Opens a Windows tool. Its window takes a few seconds to appear, so for openingMilliseconds the link says
        // "Opening..." and can't be clicked again.
        private static async Task OpenToolAsync(Button link, string fileName, string arguments, int openingMilliseconds)
        {
            object content = link.Content;
            link.IsEnabled = false;
            link.Content = "Opening...";

            await Task.Run(() =>
            {
                try
                {
                    Process.Start(fileName, arguments);
                }
                catch
                {
                    // Failed to open the tool. Do nothing.
                }
            });

            await Task.Delay(openingMilliseconds);
            link.Content = content;
            link.IsEnabled = true;
        }
    }
}
