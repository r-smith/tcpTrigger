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
            ["{SENSOR_NAME}"] = Environment.MachineName,
            ["{SOURCE_IP}"] = "192.0.2.10",
            ["{SOURCE_HOSTNAME}"] = "test-host",
            ["{SOURCE_OS_GUESS}"] = "Windows",
            ["{DESTINATION_IP}"] = "192.0.2.20",
            ["{DESTINATION_MAC}"] = "00-00-5E-00-53-01",
            ["{DESTINATION_SERVICES}"] = "tcp:445",
            ["{DETECTION_TYPE}"] = "Connection",
            ["{DETECTION_COUNT}"] = "1",
            ["{DETECTION_LOG}"] = "This is a test message from tcpTrigger."
        };

        // Returns the request body with sample values in place of the variables. The values are made safe
        // inside JSON strings, the same way the service does it.
        public static string GetSampleBody(string body)
        {
            foreach (KeyValuePair<string, string> sample in s_sampleValues)
            {
                string quoted = new JavaScriptSerializer().Serialize(sample.Value);
                body = body.Replace(sample.Key, quoted.Substring(1, quoted.Length - 2));
            }
            return body;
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
