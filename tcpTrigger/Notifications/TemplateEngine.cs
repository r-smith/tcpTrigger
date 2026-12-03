using System;
using System.Text;

namespace tcpTrigger
{
    // Fills in the {VARIABLE} placeholders in a notification template. Reads the template once, from start to
    // end, and writes each value straight into the result, so text inside a value is never read as a variable.
    internal static class TemplateEngine
    {
        // Returns the template with each variable replaced by its value. getValue takes a variable's name, such
        // as "SOURCE_IP", and returns its value, or null if there's no variable by that name. Anything that isn't
        // a known variable is left as typed.
        public static string Expand(string template, Func<string, string> getValue)
        {
            StringBuilder result = new StringBuilder(template.Length);
            int position = 0;

            while (position < template.Length)
            {
                int open = template.IndexOf('{', position);
                if (open < 0)
                {
                    break;
                }

                // Copy the text before the brace.
                result.Append(template, position, open - position);

                // A variable is an uppercase name in braces, such as {SOURCE_IP}.
                int nameEnd = ReadName(template, open + 1);
                if (nameEnd > open + 1 && nameEnd < template.Length && template[nameEnd] == '}')
                {
                    string value = getValue(template.Substring(open + 1, nameEnd - open - 1));
                    if (value != null)
                    {
                        result.Append(value);
                        position = nameEnd + 1;
                        continue;
                    }
                }

                // Not a known variable, so the brace is kept as typed.
                result.Append('{');
                position = open + 1;
            }

            result.Append(template, position, template.Length - position);
            return result.ToString();
        }

        // Returns the index just past the variable name that starts at start: uppercase letters and underscores.
        private static int ReadName(string text, int start)
        {
            int index = start;
            while (index < text.Length && ((text[index] >= 'A' && text[index] <= 'Z') || text[index] == '_'))
            {
                index++;
            }
            return index;
        }
    }
}
