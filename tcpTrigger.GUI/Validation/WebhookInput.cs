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
        // Returns the request body with sample values in place of the variables, filled in the same way the
        // service does it. The values are made safe inside JSON strings.
        public static string GetSampleBody(string body)
        {
            return TemplateEngine.Expand(body, name => EscapeJson(TemplateInput.GetSampleValue(name)));
        }

        // Escapes the text so it's safe inside a JSON string. Returns null for null, so unknown variables stay as typed.
        private static string EscapeJson(string text)
        {
            if (text == null)
            {
                return null;
            }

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

        // Returns true if the request body has a line break or tab inside a quoted string. JSON doesn't allow either
        // one there, but .NET's parser accepts them, so IsValidBody doesn't catch it. Checks the body as it will be
        // sent, with sample values in place of the variables.
        public static bool HasLineBreakInString(string body)
        {
            string json = GetSampleBody(body);
            bool inString = false;
            for (int index = 0; index < json.Length; index++)
            {
                char c = json[index];
                if (inString && c == '\\')
                {
                    // Skip the escaped character, such as the quote in \".
                    index++;
                }
                else if (c == '"')
                {
                    inString = !inString;
                }
                else if (inString && c < ' ')
                {
                    return true;
                }
            }
            return false;
        }

        // Headers that .NET normally sets itself, but that are passed through when they're set in the headers box.
        private static readonly string[] s_passThroughHeaders = { "Accept", "Content-Type", "User-Agent" };

        // The characters HTTP allows in a header name.
        private static readonly Regex s_headerNamePattern = new Regex(@"^[!#$%&'*+.^_`|~0-9A-Za-z-]+\z");

        // Reads the headers box. Takes one header per line, as Name: value, or with quotes and a trailing comma, as
        // copied from a JSON object: "Name": "value",. Also takes a whole JSON object, such as
        // {"Authorization": "Bearer abc123"}, like other tools use. Returns null if a header isn't valid, with a message
        // about it in error.
        public static List<KeyValuePair<string, string>> ParseHeaders(string text, out string error)
        {
            List<KeyValuePair<string, string>> headers = new List<KeyValuePair<string, string>>();
            string trimmed = text.Trim();

            if (trimmed.StartsWith("{", StringComparison.Ordinal) && trimmed.EndsWith("}", StringComparison.Ordinal))
            {
                Dictionary<string, object> json;
                try
                {
                    json = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(trimmed);
                }
                catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException)
                {
                    error = "The headers look like a JSON object, but it isn't valid JSON. Check that each name and value "
                        + "is in quotes, with a comma between each header.";
                    return null;
                }

                foreach (KeyValuePair<string, object> header in json)
                {
                    if (!(header.Value is string value))
                    {
                        error = $"The value of the {header.Key} header needs to be text in quotes.";
                        return null;
                    }

                    error = CheckHeader(header.Key.Trim(), value.Trim(), headers);
                    if (error != null)
                    {
                        return null;
                    }
                    headers.Add(new KeyValuePair<string, string>(header.Key.Trim(), value.Trim()));
                }

                error = null;
                return headers;
            }

            string[] lines = text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int index = 0; index < lines.Length; index++)
            {
                // A line copied from a JSON object can end with a comma.
                string line = lines[index].Trim();
                if (line.EndsWith(",", StringComparison.Ordinal))
                {
                    line = line.Substring(0, line.Length - 1).TrimEnd();
                }
                if (line.Length == 0)
                {
                    continue;
                }

                int colon = line.IndexOf(':');
                string name = colon > 0 ? RemoveQuotes(line.Substring(0, colon).Trim()) : string.Empty;
                string value = colon > 0 ? RemoveQuotes(line.Substring(colon + 1).Trim()) : string.Empty;
                if (name.Length == 0 || value.Length == 0)
                {
                    error = $"Line {index + 1} of the headers needs a name and a value, separated by a colon, "
                        + "such as Authorization: Bearer abc123.";
                    return null;
                }

                error = CheckHeader(name, value, headers);
                if (error != null)
                {
                    return null;
                }
                headers.Add(new KeyValuePair<string, string>(name, value));
            }

            error = null;
            return headers;
        }

        // Checks one header against the ones before it. Returns a message about what's wrong, or null if it's valid.
        private static string CheckHeader(string name, string value, List<KeyValuePair<string, string>> headers)
        {
            if (!s_headerNamePattern.IsMatch(name))
            {
                return $"\"{name}\" isn't a valid header name. Header names can't have spaces, and are usually "
                    + "letters, numbers, and hyphens, such as X-Api-Key.";
            }

            if (WebHeaderCollection.IsRestricted(name)
                && !s_passThroughHeaders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                return $"The {name} header can't be set here. Windows sets it when the request is sent.";
            }

            if (value.Length == 0)
            {
                return $"The {name} header needs a value.";
            }

            if (value.Any(c => c < ' ' || c > '~'))
            {
                return $"The value of the {name} header has a character that can't be sent in a header. "
                    + "Use plain letters, numbers, and symbols.";
            }

            if (headers.Any(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)))
            {
                return $"The {name} header is listed more than once.";
            }
            return null;
        }

        // Removes one pair of double quotes from around the text, if it has them.
        private static string RemoveQuotes(string text)
        {
            return text.Length >= 2 && text[0] == '"' && text[text.Length - 1] == '"'
                ? text.Substring(1, text.Length - 2)
                : text;
        }

        // Returns the headers as the headers box shows them: one "Name: value" per line.
        public static string FormatHeaders(List<KeyValuePair<string, string>> headers)
        {
            return string.Join(Environment.NewLine, headers.Select(h => $"{h.Key}: {h.Value}"));
        }
    }
}
