using System;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.ServiceProcess;
using System.Threading;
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

        private static readonly TimeSpan s_serviceTimeout = TimeSpan.FromSeconds(15);

        // Events the service writes when it finishes reloading: the applied configuration, or that the reload failed.
        private const int ConfigurationAppliedEventId = 1010;
        private const int ReloadFailedEventId = 4010;

        // How long to wait for the service to log whether a reload worked, and how often to check.
        private static readonly TimeSpan s_reloadResultWait = TimeSpan.FromSeconds(5);
        private static readonly TimeSpan s_reloadCheckInterval = TimeSpan.FromMilliseconds(100);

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

        // Returns the ID of the newest event in the tcpTrigger log, 0 if it's empty, or null if it can't be read.
        private static long? GetNewestRecordId()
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

        // Watches the event log for the service's reload result, written after afterRecordId. Returns true for the
        // applied configuration, false for a failed reload, or null if neither appears in time or the log can't be
        // read.
        private static bool? WaitForReloadResult(long afterRecordId)
        {
            string queryText = $"*[System[Provider[@Name='tcpTrigger'] and "
                + $"(EventID={ConfigurationAppliedEventId} or EventID={ReloadFailedEventId}) and EventRecordID > {afterRecordId}]]";

            Stopwatch stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed < s_reloadResultWait)
            {
                try
                {
                    // Newest first, so a failure logged after the applied configuration wins.
                    EventLogQuery query = new EventLogQuery(LogName, PathType.LogName, queryText) { ReverseDirection = true };
                    using (EventLogReader reader = new EventLogReader(query))
                    using (EventRecord record = reader.ReadEvent())
                    {
                        if (record != null)
                        {
                            return record.Id == ConfigurationAppliedEventId;
                        }
                    }
                }
                catch
                {
                    return null;
                }
                Thread.Sleep(s_reloadCheckInterval);
            }
            return null;
        }
    }
}
