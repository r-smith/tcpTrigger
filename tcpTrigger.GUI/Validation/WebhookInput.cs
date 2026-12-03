using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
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

        // Returns the text with sample values in place of the variables, for a test message.
        public static string GetSampleText(string text)
        {
            return TemplateEngine.Expand(text, name => s_sampleValues.TryGetValue(name, out string value) ? value : null);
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

        // Headers that .NET normally sets itself, but that are passed through when they're set in the headers box.
        private static readonly string[] s_passThroughHeaders = { "Accept", "Content-Type", "User-Agent" };

        // The characters HTTP allows in a header name.
        private static readonly Regex s_headerNamePattern = new Regex(@"^[!#$%&'*+.^_`|~0-9A-Za-z-]+\z");

        // Reads the headers box: one "Name: value" per line, with blank lines skipped. Returns null if a line isn't
        // valid, with a message about it in error.
        public static List<KeyValuePair<string, string>> ParseHeaders(string text, out string error)
        {
            List<KeyValuePair<string, string>> headers = new List<KeyValuePair<string, string>>();
            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);

            for (int index = 0; index < lines.Length; index++)
            {
                if (string.IsNullOrWhiteSpace(lines[index]))
                {
                    continue;
                }

                int colon = lines[index].IndexOf(':');
                string name = colon > 0 ? lines[index].Substring(0, colon).Trim() : string.Empty;
                string value = colon > 0 ? lines[index].Substring(colon + 1).Trim() : string.Empty;

                if (name.Length == 0 || value.Length == 0)
                {
                    error = $"Line {index + 1} of the headers needs a name and a value, separated by a colon, "
                        + "such as Authorization: Bearer abc123.";
                    return null;
                }

                if (!s_headerNamePattern.IsMatch(name))
                {
                    error = $"\"{name}\" isn't a valid header name. Header names can't have spaces, and are usually "
                        + "letters, numbers, and hyphens, such as X-Api-Key.";
                    return null;
                }

                if (WebHeaderCollection.IsRestricted(name)
                    && !s_passThroughHeaders.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    error = $"The {name} header can't be set here. Windows sets it when the request is sent.";
                    return null;
                }

                if (value.Any(c => c < ' ' || c > '~'))
                {
                    error = $"The value of the {name} header has a character that can't be sent in a header. "
                        + "Use plain letters, numbers, and symbols.";
                    return null;
                }

                if (headers.Any(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)))
                {
                    error = $"The {name} header is listed more than once.";
                    return null;
                }

                headers.Add(new KeyValuePair<string, string>(name, value));
            }

            error = null;
            return headers;
        }

        // Returns the headers as the headers box shows them: one "Name: value" per line.
        public static string FormatHeaders(List<KeyValuePair<string, string>> headers)
        {
            return string.Join(Environment.NewLine, headers.Select(h => $"{h.Key}: {h.Value}"));
        }
    }
}
