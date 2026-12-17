using System;
using System.Collections.Generic;

namespace tcpTrigger.GUI.Validation
{
    // Helpers for notification templates, using the service's template engine:
    //   - Checks a template for mistakes, such as an unknown variable or a block with no end.
    //   - Fills in a template with sample values, for test messages.
    internal static class TemplateInput
    {
        // Sample values for the variables, used for test messages and to check a webhook's request body.
        private static readonly Dictionary<string, string> s_sampleValues = new Dictionary<string, string>
        {
            ["SENSOR_NAME"] = Environment.MachineName,
            ["SOURCE_IP"] = "192.0.2.219",
            ["SOURCE_HOSTNAME"] = "test-host",
            ["SOURCE_OS_GUESS"] = "Windows",
            ["DESTINATION_IP"] = "192.0.2.10",
            ["DESTINATION_MAC"] = "00-00-5E-00-53-01",
            ["DESTINATION_SERVICES"] = "tcp:445",
            ["DETECTION_TYPE"] = "Connection",
            ["DETECTION_COUNT"] = "1",
            ["LOOKUP_NAME"] = "fs-backup02",
            ["ANSWERED_ADDRESS"] = "192.0.2.219"
        };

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
        // field is the box's name to use in the message, such as "email body".
        public static string FindBatchMistake(string template, string field)
        {
            return Describe(TemplateEngine.FindMistake(template, name => Array.IndexOf(s_batchVariables, name) >= 0), field);
        }

        // Returns a message about the first mistake in a one-line email or webhook field, such as an email subject or a
        // webhook title, or in the arguments of a command run once per source IP. Returns null if there's none.
        // {DETECTION_LOG} isn't allowed, since it adds a line for each detection.
        public static string FindSingleLineMistake(string template, string field)
        {
            bool usesDetectionLog = false;
            string mistake = TemplateEngine.FindMistake(template, name =>
            {
                if (name == "DETECTION_LOG")
                {
                    usesDetectionLog = true;
                    return false;
                }
                return Array.IndexOf(s_batchVariables, name) >= 0;
            });

            if (usesDetectionLog)
            {
                mistake = "{DETECTION_LOG} can't be used here, since it adds a line for each detection.";
            }
            return Describe(mistake, field);
        }

        // Returns a message about the first mistake in a command's arguments, or null if there's none.
        public static string FindCommandMistake(string template, string field)
        {
            return Describe(TemplateEngine.FindMistake(template, name => Array.IndexOf(s_commandVariables, name) >= 0), field);
        }

        // Returns the text with sample values in place of the variables, for a test message.
        public static string GetSampleText(string text)
        {
            return TemplateEngine.Expand(text, GetSampleValue);
        }

        // Returns a variable's sample value, or null if there's no variable by that name.
        public static string GetSampleValue(string name)
        {
            // A log line like the service writes, with the current time.
            if (name == "DETECTION_LOG")
            {
                return $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  Tried connecting to TCP port 445 on 192.0.2.10";
            }
            return s_sampleValues.TryGetValue(name, out string value) ? value : null;
        }

        private static string Describe(string mistake, string field)
        {
            return mistake == null ? null : $"There's a mistake in the {field}.{Environment.NewLine}{Environment.NewLine}{mistake}";
        }
    }
}
