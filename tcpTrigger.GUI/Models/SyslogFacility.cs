namespace tcpTrigger.GUI.Models
{
    // The syslog facilities a syslog notification can use, with their codes from RFC 5424. The config file uses
    // their names in lowercase, such as local0.
    public enum SyslogFacility
    {
        User = 1,
        Daemon = 3,
        Auth = 4,
        AuthPriv = 10,
        Local0 = 16,
        Local1 = 17,
        Local2 = 18,
        Local3 = 19,
        Local4 = 20,
        Local5 = 21,
        Local6 = 22,
        Local7 = 23
    }
}
