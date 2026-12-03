using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        private const string IconStopped = "icon.exclamation-circle";
        private const string ButtonContentStartService = "Start service";
        private const string ButtonContentStartingService = "Starting...";
        private const string ButtonContentStopService = "Stop service";
        private const string ButtonContentStoppingService = "Stopping...";

        // The most events to show.
        private const int MaxEvents = 500;

        private readonly DispatcherTimer _timer;
        private readonly ObservableCollection<StatusEvent> _events = new ObservableCollection<StatusEvent>();

        // Reads and watches the events while this tab is on screen.
        private StatusLogWatcher _logWatcher;

        // True while a start or stop is in progress.
        private bool _isBusy;

        // Whether the last check found the service running.
        private bool _isRunning;

        public SettingsStatus()
        {
            InitializeComponent();

            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5)
            };
            _timer.Tick += Timer_Tick;
            EventList.ItemsSource = _events;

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
            EventsMessage.Visibility = Visibility.Collapsed;

            StatusLogWatcher watcher = new StatusLogWatcher();
            watcher.EventReceived += statusEvent => Dispatcher.BeginInvoke(new Action(() => AddNewEvent(watcher, statusEvent)));
            _logWatcher = watcher;
            EventsSpinner.Visibility = Visibility.Visible;

            List<StatusEvent> events;
            try
            {
                events = await Task.Run(() => watcher.Start(MaxEvents));
            }
            catch (Exception ex)
            {
                if (_logWatcher == watcher)
                {
                    EventsSpinner.Visibility = Visibility.Collapsed;
                    ShowEventsMessage($"The tcpTrigger event log couldn't be read.{Environment.NewLine}{Environment.NewLine}{ex.Message}");
                }
                return;
            }

            // Skip the events if the tab was left while reading. A new read shows its own spinner.
            if (_logWatcher != watcher)
            {
                return;
            }
            EventsSpinner.Visibility = Visibility.Collapsed;

            // Events that arrived while reading are newer, so they're already at the top.
            foreach (StatusEvent statusEvent in events)
            {
                _events.Add(statusEvent);
            }
            TrimEvents();
            if (_events.Count == 0)
            {
                ShowEventsMessage("No events yet.");
            }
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
            EventsMessage.Visibility = Visibility.Collapsed;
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

        private void ShowEventsMessage(string text)
        {
            EventsMessage.Text = text;
            EventsMessage.Visibility = Visibility.Visible;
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
                _isRunning = status == ServiceControllerStatus.Running;
                ServiceStatus.Text = GetStatusText(status);

                switch (status)
                {
                    case ServiceControllerStatus.Running:
                        ServiceControlButtonText.Text = ButtonContentStopService;
                        ServiceControl.IsEnabled = true;
                        StatusImage.Source = (DrawingImage)Application.Current.Resources[IconRunning];
                        break;
                    case ServiceControllerStatus.Stopped:
                        ServiceControlButtonText.Text = ButtonContentStartService;
                        ServiceControl.IsEnabled = true;
                        StatusImage.Source = (DrawingImage)Application.Current.Resources[IconStopped];
                        break;
                    default:
                        ServiceControlButtonText.Text = ButtonContentStartService;
                        ServiceControl.IsEnabled = false;
                        StatusImage.Source = (DrawingImage)Application.Current.Resources[IconStopped];
                        break;
                }
            }
            catch (InvalidOperationException)
            {
                _isRunning = false;
                ServiceStatus.Text = "not installed";
                ServiceControlButtonText.Text = ButtonContentStartService;
                ServiceControl.IsEnabled = false;
                StatusImage.Source = (DrawingImage)Application.Current.Resources[IconStopped];
            }
            catch
            {
                _isRunning = false;
                ServiceStatus.Text = "unavailable";
                ServiceControlButtonText.Text = ButtonContentStartService;
                ServiceControl.IsEnabled = false;
                StatusImage.Source = (DrawingImage)Application.Current.Resources[IconStopped];
            }
        }

        private async void ServiceControl_Click(object sender, RoutedEventArgs e)
        {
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
                error = await ElevatedServiceControl.StopAsync();
            }
            else
            {
                action = "start";
                ServiceControlButtonText.Text = ButtonContentStartingService;
                error = await ElevatedServiceControl.StartAsync();
            }

            _isBusy = false;
            Spinner.Visibility = Visibility.Collapsed;
            ShieldIcon.Visibility = Visibility.Visible;
            ServiceControl.IsEnabled = true;
            CheckServiceStatus();

            if (error != null)
            {
                // Shown in the Settings window's dialog overlay.
                SettingsWindow settingsWindow = (SettingsWindow)Window.GetWindow(this);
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

        // Opens Event Viewer at the tcpTrigger log.
        private async void OpenEventViewer_Click(object sender, RoutedEventArgs e)
        {
            await Task.Run(() =>
            {
                try
                {
                    Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "eventvwr.exe"), "/c:tcpTrigger");
                }
                catch
                {
                    // Failed to open Event Viewer. Do nothing.
                }
            });
        }

        private async void OpenServices_Click(object sender, RoutedEventArgs e)
        {
            await Task.Run(() =>
            {
                try
                {
                    Process.Start(System.IO.Path.Combine(Environment.SystemDirectory, "services.msc"));
                }
                catch
                {
                    // Failed to open services.msc. Do nothing.
                }
            });
        }
    }
}
