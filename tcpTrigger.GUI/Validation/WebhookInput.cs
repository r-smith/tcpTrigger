using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace tcpTrigger.GUI.Validation
{
    // Validation for webhook notification fields.
    internal static class WebhookInput
    {
        // Sample values for the variables, used to check the request body and to send a test.
        private static readonly Dictionary<string, string> s_sampleValues = new Dictionary<string, string>
        {
            ["SENSOR_NAME"] = Environment.MachineName,
            ["SOURCE_IP"] = "192.0.2.10",
            ["SOURCE_HOSTNAME"] = "test-host",
            ["SOURCE_OS_GUESS"] = "Windows",
            ["DESTINATION_IP"] = "192.0.2.20",
            ["DESTINATION_MAC"] = "00-00-5E-00-53-01",
            ["DESTINATION_SERVICES"] = "tcp:445",
            ["DETECTION_TYPE"] = "Connection",
            ["DETECTION_COUNT"] = "1",
            ["DETECTION_LOG"] = "This is a test message from tcpTrigger.",
            ["LOOKUP_NAME"] = "fs-backup02",
            ["ANSWERED_ADDRESS"] = "192.0.2.10"
        };

        // Returns the request body with sample values in place of the variables, filled in the same way the
        // service does it. The values are made safe inside JSON strings.
        public static string GetSampleBody(string body)
        {
            return TemplateEngine.Expand(body, name => s_sampleValues.TryGetValue(name, out string value) ? EscapeJson(value) : null);
        }

        // Escapes the text so it's safe inside a JSON string.
        private static string EscapeJson(string text)
        {
            // Serialize returns the text as a quoted JSON string. The quotes are removed, since the body has its own.
            string quoted = new JavaScriptSerializer().Serialize(text);
            return quoted.Substring(1, quoted.Length - 2);
        }

        // Returns true if the request body is valid JSON, after filling in its variables with sample values.
        public static bool IsValidBody(string body)
        {
            try
            {
                new JavaScriptSerializer().DeserializeObject(GetSampleBody(body));
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }
    }
}
