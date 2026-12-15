using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.ServiceProcess;
using System.Threading;
using tcpTrigger.GUI.Configuration;
using tcpTrigger.GUI.Interop;

namespace tcpTrigger.GUI.Services
{
    // Queries and controls the tcpTrigger Windows service.
    internal static class TcpTriggerService
    {
        public const string ServiceName = "tcpTrigger";

        // The event log the service writes its status events to, including the reload result.
        private const string LogName = "tcpTrigger/Operational";

        // Custom service command that tells the service to reload its configuration file.
        // Must match TcpTriggerService.ReloadConfigurationCommand in the tcpTrigger service.
        private const int ReloadConfigurationCommand = 128;

        // Custom service command that tells the service to send the test email in ConfigPaths.TestEmailFileName.
        // Must match TcpTriggerService.SendTestEmailCommand in the tcpTrigger service.
        private const int SendTestEmailCommand = 129;

        private static readonly TimeSpan s_serviceTimeout = TimeSpan.FromSeconds(15);

        // Events the service writes when it finishes reloading: the applied configuration, or that the reload failed.
        private const int ConfigurationAppliedEventId = 1010;
        private const int ReloadFailedEventId = 4010;

        // Events the service writes when it finishes a test email.
        private const int TestEmailSentEventId = 1041;
        private const int TestEmailFailedEventId = 4042;

        // How long to wait for the service to log a test email's result. Signing in and sending can each take up to
        // a minute when Microsoft 365 is slow.
        private static readonly TimeSpan s_testEmailResultWait = TimeSpan.FromMinutes(2);

        // How long to wait for the service to log whether a reload worked.
        private static readonly TimeSpan s_reloadResultWait = TimeSpan.FromSeconds(5);

        // How often to check the event log while waiting for a result.
        private static readonly TimeSpan s_resultCheckInterval = TimeSpan.FromMilliseconds(100);

        // How long to watch for the service stopping after a reload, which means the reload failed. Only used when
        // the event log can't tell.
        private static readonly TimeSpan s_reloadFailureWait = TimeSpan.FromSeconds(3);

        // Throws InvalidOperationException if the service isn't installed.
        public static ServiceControllerStatus GetStatus()
        {
            using (ServiceController service = new ServiceController(ServiceName))
            {
                return service.Status;
            }
        }

        // True if this user can start and stop the service without a UAC prompt: an administrator running elevated, or
        // a member of the group the installer's DELEGATESID option gives access to. Opens the service with only those
        // rights to find out, which changes nothing.
        public static bool CanControl()
        {
            IntPtr manager = NativeMethods.OpenSCManager(null, null, NativeMethods.SC_MANAGER_CONNECT);
            if (manager == IntPtr.Zero)
            {
                return false;
            }

            try
            {
                IntPtr service = NativeMethods.OpenService(
                    manager, ServiceName, NativeMethods.SERVICE_START | NativeMethods.SERVICE_STOP);
                if (service == IntPtr.Zero)
                {
                    return false;
                }
                NativeMethods.CloseServiceHandle(service);
                return true;
            }
            finally
            {
                NativeMethods.CloseServiceHandle(manager);
            }
        }

        // Start and Stop require the rights CanControl checks for.
        // Each returns true if the service ends up in the requested state.
        public static bool Start()
        {
            try
            {
                using (ServiceController service = new ServiceController(ServiceName))
                {
                    if (service.Status == ServiceControllerStatus.Running)
                    {
                        return true;
                    }
                    else if (service.Status == ServiceControllerStatus.Stopped)
                    {
                        service.Start();
                        service.WaitForStatus(ServiceControllerStatus.Running, s_serviceTimeout);
                        return true;
                    }
                    else
                    {
                        return false;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool Stop()
        {
            try
            {
                using (ServiceController service = new ServiceController(ServiceName))
                {
                    if (service.Status == ServiceControllerStatus.Stopped)
                    {
                        return true;
                    }
                    else if (service.Status == ServiceControllerStatus.Running)
                    {
                        service.Stop();
                        service.WaitForStatus(ServiceControllerStatus.Stopped, s_serviceTimeout);
                        return true;
                    }
                    else
                    {
                        return false;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        // Tells a running service to reload its configuration file. Blocks until the service logs whether the
        // reload worked, usually well under a second, so call it from a background thread.
        // Returns true if the service reloaded, or if it isn't running or isn't installed, since
        // there's nothing to reload. Returns false if the command couldn't be sent, or if the
        // service stopped, which it does when the new configuration can't be loaded.
        public static bool Reload()
        {
            try
            {
                using (ServiceController service = new ServiceController(ServiceName))
                {
                    ServiceControllerStatus status;
                    try
                    {
                        status = service.Status;
                    }
                    catch (InvalidOperationException)
                    {
                        // The service isn't installed.
                        return true;
                    }

                    if (status != ServiceControllerStatus.Running)
                    {
                        // A stopped service reads the configuration when it starts.
                        return true;
                    }

                    long? newestRecordId = GetNewestRecordId();
                    service.ExecuteCommand(ReloadConfigurationCommand);

                    // The service logs whether the reload worked.
                    if (newestRecordId != null)
                    {
                        bool? reloaded = WaitForReloadResult(newestRecordId.Value);
                        if (reloaded != null)
                        {
                            return reloaded.Value;
                        }
                    }

                    // The event log couldn't tell, so watch for the service stopping instead.
                    try
                    {
                        service.WaitForStatus(ServiceControllerStatus.Stopped, s_reloadFailureWait);
                        return false;
                    }
                    catch (System.ServiceProcess.TimeoutException)
                    {
                        // Still running, so the reload succeeded.
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        // Has the service send `test`, which needs write access to the configuration's folder and the right to send the
        // service commands. Blocks until the service logs the result, so call it from a background thread. Returns
        // whether the email was sent, and the message to show: the service's result, or why there isn't one.
        public static (bool Sent, string Message) SendTestEmail(TestEmailFile test)
        {
            try
            {
                using (ServiceController service = new ServiceController(ServiceName))
                {
                    if (service.Status != ServiceControllerStatus.Running)
                    {
                        return (false, "The tcpTrigger service isn't running, so it can't send the test email. Start the service, then try again.");
                    }

                    test.Save();
                    long? newestRecordId = GetNewestRecordId();
                    service.ExecuteCommand(SendTestEmailCommand);

                    EventRecord result = newestRecordId == null
                        ? null
                        : WaitForEvent(newestRecordId.Value, TestEmailSentEventId, TestEmailFailedEventId, s_testEmailResultWait);
                    if (result == null)
                    {
                        return (false, "The tcpTrigger service didn't report whether the test email was sent. Check the Status tab.");
                    }
                    using (result)
                    {
                        return (result.Id == TestEmailSentEventId, result.Properties[0].Value as string);
                    }
                }
            }
            catch (Exception ex)
            {
                return (false, $"The test email couldn't be handed to the tcpTrigger service.{Environment.NewLine}{Environment.NewLine}{ex.Message}");
            }
            finally
            {
                TestEmailFile.Delete();
            }
        }

        // Returns the ID of the newest event in the tcpTrigger log, 0 if it's empty, or null if it can't be read.
        public static long? GetNewestRecordId()
        {
            try
            {
                EventLogQuery query = new EventLogQuery(LogName, PathType.LogName) { ReverseDirection = true };
                using (EventLogReader reader = new EventLogReader(query))
                using (EventRecord record = reader.ReadEvent())
                {
                    return record?.RecordId ?? 0;
                }
            }
            catch
            {
                return null;
            }
        }

        // Returns the messages of the warnings and errors the service wrote while applying its configuration: those
        // written after afterRecordId, up to its next applied configuration or failed reload event. Returns an empty
        // list if there are none, or if the log can't be read.
        public static List<string> GetConfigurationWarnings(long afterRecordId)
        {
            List<string> messages = new List<string>();
            string queryText = $"*[System[Provider[@Name='tcpTrigger'] and EventRecordID > {afterRecordId}]]";
            try
            {
                EventLogQuery query = new EventLogQuery(LogName, PathType.LogName, queryText);
                using (EventLogReader reader = new EventLogReader(query))
                {
                    EventRecord record;
                    while ((record = reader.ReadEvent()) != null)
                    {
                        using (record)
                        {
                            if (record.Id == ConfigurationAppliedEventId || record.Id == ReloadFailedEventId)
                            {
                                break;
                            }
                            if (record.Level == (byte)StandardEventLevel.Warning
                                || record.Level == (byte)StandardEventLevel.Error)
                            {
                                string message = record.Properties.Count > 0 ? record.Properties[0].Value as string : null;
                                if (!string.IsNullOrEmpty(message))
                                {
                                    messages.Add(message);
                                }
                            }
                        }
                    }
                }
            }
            catch
            {
                // The log can't be read, so there's nothing to show.
            }
            return messages;
        }

        // Watches the event log for the service's reload result, written after afterRecordId. Returns true for the
        // applied configuration, false for a failed reload, or null if neither appears in time or the log can't be
        // read.
        private static bool? WaitForReloadResult(long afterRecordId)
        {
            using (EventRecord record = WaitForEvent(afterRecordId, ConfigurationAppliedEventId, ReloadFailedEventId, s_reloadResultWait))
            {
                return record == null ? (bool?)null : record.Id == ConfigurationAppliedEventId;
            }
        }

        // Watches the event log for an event with either ID, written after afterRecordId. Returns the newest one, so
        // a failure logged after a success wins, or null if neither appears within `wait` or the log can't be read.
        private static EventRecord WaitForEvent(long afterRecordId, int firstId, int secondId, TimeSpan wait)
        {
            string queryText = $"*[System[Provider[@Name='tcpTrigger'] and "
                + $"(EventID={firstId} or EventID={secondId}) and EventRecordID > {afterRecordId}]]";

            Stopwatch stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < wait)
            {
                try
                {
                    EventLogQuery query = new EventLogQuery(LogName, PathType.LogName, queryText) { ReverseDirection = true };
                    using (EventLogReader reader = new EventLogReader(query))
                    {
                        EventRecord record = reader.ReadEvent();
                        if (record != null)
                        {
                            return record;
                        }
                    }
                }
                catch
                {
                    return null;
                }
                Thread.Sleep(s_resultCheckInterval);
            }
            return null;
        }
    }
}
