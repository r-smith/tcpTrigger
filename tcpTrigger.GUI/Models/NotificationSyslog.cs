namespace tcpTrigger.GUI.Models
{
    public class NotificationSyslog : Notification
    {
        public const string DefaultPort = "514";

        public NotificationSyslog()
        {
            Type = NotificationType.Syslog;
            Name = "Send to syslog";
            Port = DefaultPort;
            Facility = SyslogFacility.Local0;
        }

        public string Server { get; set; }
        public string Port { get; set; }
        public SyslogProtocol Protocol { get; set; }
        public SyslogFacility Facility { get; set; }
    }
}
