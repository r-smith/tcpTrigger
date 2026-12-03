using System;

namespace tcpTrigger.GUI.Validation
{
    // Checks notification templates for mistakes, with the same rules the service uses to fill them in.
    internal static class TemplateInput
    {
        // Variables the service fills in for an email or a webhook.
        private static readonly string[] s_batchVariables =
        {
            "SENSOR_NAME", "SOURCE_IP", "SOURCE_HOSTNAME", "SOURCE_OS_GUESS", "DESTINATION_IP", "DESTINATION_MAC",
            "DESTINATION_SERVICES", "DETECTION_TYPE", "DETECTION_COUNT", "DETECTION_LOG", "LOOKUP_NAME", "ANSWERED_ADDRESS"
        };

        // Variables the service fills in for a command.
        private static readonly string[] s_commandVariables =
        {
            "SENSOR_NAME", "SOURCE_IP", "SOURCE_PORT", "SOURCE_HOSTNAME", "SOURCE_OS_GUESS", "DESTINATION_IP",
            "DESTINATION_PORT", "DESTINATION_HOSTNAME", "DESTINATION_MAC", "DETECTION_TYPE", "PROTOCOL", "TCP_FLAGS",
            "ICMP_TYPE", "TTL", "TIMESTAMP", "LOOKUP_NAME", "ANSWERED_ADDRESS"
        };

        // Returns a message about the first mistake in an email or webhook template, or null if there's none.
        // field names the box for the message, such as "email body".
        public static string FindBatchMistake(string template, string field)
        {
            return Describe(TemplateEngine.FindMistake(template, name => Array.IndexOf(s_batchVariables, name) >= 0), field);
        }

        // Returns a message about the first mistake in a command's arguments, or null if there's none.
        public static string FindCommandMistake(string template, string field)
        {
            return Describe(TemplateEngine.FindMistake(template, name => Array.IndexOf(s_commandVariables, name) >= 0), field);
        }

        private static string Describe(string mistake, string field)
        {
            return mistake == null ? null : $"There's a mistake in the {field}.{Environment.NewLine}{Environment.NewLine}{mistake}";
        }
    }
}
