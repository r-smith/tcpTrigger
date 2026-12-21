namespace tcpTrigger.GUI.Configuration
{
    // XML node paths for the tcpTrigger configuration file.
    // The legacy format section uses the same names as ConfigNames in the service.
    internal static class ConfigNames
    {
        // ----- Current format -----

        // Paths to the main config sections: detection settings, notifications, and ignore rules.
        public const string DetectionIcmp = "/tcpTrigger/detection/icmp";
        public const string DetectionTcp = "/tcpTrigger/detection/tcp";
        public const string DetectionUdp = "/tcpTrigger/detection/udp";
        public const string DetectionIPv6 = "/tcpTrigger/detection/ipv6";
        public const string DetectionNamePoisoning = "/tcpTrigger/detection/namePoisoning";
        public const string Notifications = "/tcpTrigger/notifications/notification";
        public const string IgnoreRules = "/tcpTrigger/ignoreRules/rule";

        // Values of the `type` attribute on <notification> elements.
        public const string NotificationTypeEmail = "email";
        public const string NotificationTypeLogFile = "logFile";
        public const string NotificationTypeCommand = "command";
        public const string NotificationTypeWebhook = "webhook";
        public const string NotificationTypeSyslog = "syslog";

        // Values of the <sendMethod> element in email notifications.
        public const string EmailSendMethodSmtp = "smtp";
        public const string EmailSendMethodMicrosoft365 = "microsoft365";

        // Values of the <authMethod> element in email notifications that send with Microsoft 365.
        public const string EmailAuthMethodClientSecret = "clientSecret";
        public const string EmailAuthMethodCertificate = "certificate";

        // The root element of the test email file (ConfigPaths.TestEmailFileName). Must match the service.
        public const string TestEmailRoot = "emailTest";

        // Format of dates, such as <clientSecretExpires> in email notifications.
        public const string DateFormat = "yyyy-MM-dd";

        // Values of the <security> element in email notifications.
        public const string EmailSecurityNone = "none";
        public const string EmailSecurityStartTls = "starttls";
        public const string EmailSecurityTls = "tls";

        // Values of the <platform> element in webhook notifications.
        public const string WebhookPlatformMicrosoftTeams = "teams";
        public const string WebhookPlatformSlack = "slack";
        public const string WebhookPlatformDiscord = "discord";
        public const string WebhookPlatformGoogleChat = "googlechat";
        public const string WebhookPlatformNtfy = "ntfy";
        public const string WebhookPlatformWebex = "webex";
        public const string WebhookPlatformCustom = "custom";

        // Values of the <sendMethod> element in webhook notifications.
        public const string WebhookSendMethodWebhook = "webhook";
        public const string WebhookSendMethodBot = "bot";

        // Values of the <frequency> element in command notifications.
        public const string CommandFrequencyEveryDetection = "everyDetection";
        public const string CommandFrequencyGroupedBySource = "groupedBySource";

        // Values of the <protocol> element in syslog notifications.
        public const string SyslogProtocolUdp = "udp";
        public const string SyslogProtocolTcp = "tcp";
        public const string SyslogProtocolTls = "tls";

        // ----- Legacy format: version 1.3.5 and earlier -----
        // NetworkInterfaceExcludeListDeviceGuid is also used by the current format.

        public const string EnabledComponentsTcp = "/tcpTrigger/enabledComponents/tcp";
        public const string EnabledComponentsUdp = "/tcpTrigger/enabledComponents/udp";
        public const string EnabledComponentsIcmp = "/tcpTrigger/enabledComponents/icmp";
        public const string MonitoredPortsTcpInclude = "/tcpTrigger/monitoredPorts/tcp/include";
        public const string MonitoredPortsTcpExclude = "/tcpTrigger/monitoredPorts/tcp/exclude";
        public const string MonitoredPortsUdpInclude = "/tcpTrigger/monitoredPorts/udp/include";
        public const string MonitoredPortsUdpExclude = "/tcpTrigger/monitoredPorts/udp/exclude";
        public const string EndpointIgnoreListIpAddress = "/tcpTrigger/endpointIgnoreList/ipAddress";
        public const string NetworkInterfaceExcludeListDeviceGuid = "/tcpTrigger/networkInterfaceExcludeList/deviceGuid";
        public const string EnabledActionsLog = "/tcpTrigger/enabledActions/log";
        public const string EnabledActionsEmailNotification = "/tcpTrigger/enabledActions/emailNotification";
        public const string EnabledActionsExecuteCommand = "/tcpTrigger/enabledActions/executeCommand";
        public const string ActionSettingsLogPath = "/tcpTrigger/actionSettings/logPath";
        public const string ActionSettingsCommandPath = "/tcpTrigger/actionSettings/command/path";
        public const string ActionSettingsCommandArguments = "/tcpTrigger/actionSettings/command/arguments";
        public const string EmailServer = "/tcpTrigger/email/server";
        public const string EmailPort = "/tcpTrigger/email/port";
        public const string EmailIsTlsEnabled = "/tcpTrigger/email/isTlsEnabled";
        public const string EmailUsername = "/tcpTrigger/email/username";
        public const string EmailPassword = "/tcpTrigger/email/password";
        public const string EmailRecipientListAddress = "/tcpTrigger/email/recipientList/address";
        public const string EmailSenderAddress = "/tcpTrigger/email/sender/address";
        public const string EmailSenderDisplayName = "/tcpTrigger/email/sender/displayName";
        public const string EmailMessageSubject = "/tcpTrigger/email/message/subject";
        public const string EmailMessageBody = "/tcpTrigger/email/message/body";
        public const string EmailOptionsRateLimitSeconds = "/tcpTrigger/email/options/rateLimitSeconds";
        public const string EmailOptionsBufferSeconds = "/tcpTrigger/email/options/bufferSeconds";
    }
}
