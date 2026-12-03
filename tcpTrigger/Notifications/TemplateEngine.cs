using System;
using System.Text;

namespace tcpTrigger
{
    // Fills in the variables in a notification template. Reads the template once, from start to end, and writes
    // each value straight into the result, so text inside a value is never read as part of the template.
    //   {NAME}             The variable's value.
    //   {NAME|text}        The variable's value, or the text if the value is empty. The text ends at the first }
    //                      and stays on one line.
    //   {?NAME}...{/NAME}  A block. The text between the tags is shown if the variable has a value, and left out
    //                      if it's empty. A block can't go inside another block.
    // A block tag on a line of its own is removed along with that line. When a block's variable is empty and the
    // block takes up whole lines, those lines are removed too. Anything else, such as an unknown name or a block
    // with no end, is left as typed.
    // The GUI links this file, to check templates before they're saved and to fill in sample values.
    internal static class TemplateEngine
    {
        private enum TagKind
        {
            Variable,
            BlockStart,
            BlockEnd
        }

        // A tag in the template: where it is, what kind it is, and its variable's name and value.
        private struct Tag
        {
            public TagKind Kind;
            public string Name;
            public string Value;
            public string DefaultText;
            public int Start;
            public int End;
        }

        // Ends the text of a default: the closing brace, or the end of the line.
        private static readonly char[] s_defaultTextEnd = { '}', '\r', '\n' };

        // Returns the filled-in template. getValue takes a variable's name, such as "SOURCE_IP", and returns its
        // value, or null if there's no variable by that name.
        public static string Expand(string template, Func<string, string> getValue)
        {
            StringBuilder result = new StringBuilder(template.Length);
            int position = 0;
            int brace;

            while ((brace = template.IndexOf('{', position)) >= 0)
            {
                bool isTag = TryReadTag(template, brace, getValue, out Tag tag);
                if (isTag && tag.Kind == TagKind.Variable)
                {
                    result.Append(template, position, brace - position);
                    result.Append(tag.Value.Length == 0 && tag.DefaultText != null ? tag.DefaultText : tag.Value);
                    position = tag.End;
                }
                else if (isTag && tag.Kind == TagKind.BlockStart && TryFindBlockEnd(template, tag, getValue, out Tag end))
                {
                    position = AppendBlock(result, template, position, tag, end, getValue);
                }
                else
                {
                    // Not a tag, or a block tag without its other half, so the brace is kept as typed.
                    result.Append(template, position, brace + 1 - position);
                    position = brace + 1;
                }
            }

            result.Append(template, position, template.Length - position);
            return result.ToString();
        }

        // Checks the template for mistakes, for the GUI to show before saving. isVariable returns true for a
        // variable name the template can use. Returns a description of the first mistake, or null if there's none.
        public static string FindMistake(string template, Func<string, bool> isVariable)
        {
            string openBlock = null;
            int brace = template.IndexOf('{');

            while (brace >= 0)
            {
                // The same shapes Expand reads: {NAME}, {NAME|text}, {?NAME}, and {/NAME}. Anything else is
                // plain text.
                int index = brace + 1;
                char marker = index < template.Length && (template[index] == '?' || template[index] == '/') ? template[index] : '\0';
                if (marker != '\0')
                {
                    index++;
                }

                int nameEnd = ReadName(template, index);
                if (nameEnd > index && nameEnd < template.Length && (template[nameEnd] == '}' || template[nameEnd] == '|'))
                {
                    string name = template.Substring(index, nameEnd - index);
                    string tag = marker == '\0' ? $"{{{name}}}" : $"{{{marker}{name}}}";

                    if (!isVariable(name))
                    {
                        return $"{tag} isn't a variable that can be used here.";
                    }

                    if (template[nameEnd] == '|')
                    {
                        if (marker != '\0')
                        {
                            return $"{tag} can't have default text. Only a variable can, such as {{{name}|text}}.";
                        }
                        int close = template.IndexOfAny(s_defaultTextEnd, nameEnd + 1);
                        if (close < 0 || template[close] != '}')
                        {
                            return $"The default text for {{{name}|...}} needs a closing }} on the same line.";
                        }
                    }
                    else if (marker == '?')
                    {
                        if (openBlock != null)
                        {
                            return $"{tag} is inside the {{?{openBlock}}} block. A block can't go inside another block.";
                        }
                        openBlock = name;
                    }
                    else if (marker == '/')
                    {
                        if (openBlock == null)
                        {
                            return $"{tag} has no {{?{name}}} before it.";
                        }
                        if (openBlock != name)
                        {
                            return $"{tag} doesn't match {{?{openBlock}}}. End that block with {{/{openBlock}}} first.";
                        }
                        openBlock = null;
                    }
                }

                brace = template.IndexOf('{', brace + 1);
            }

            return openBlock == null ? null : $"{{?{openBlock}}} has no {{/{openBlock}}} after it.";
        }

        // Reads the tag that starts at the brace: {NAME}, {NAME|text}, {?NAME}, or {/NAME}. Returns false if
        // there's no tag there, or if NAME isn't a known variable.
        private static bool TryReadTag(string template, int brace, Func<string, string> getValue, out Tag tag)
        {
            tag = new Tag { Kind = TagKind.Variable, Start = brace };
            int index = brace + 1;
            if (index < template.Length && template[index] == '?')
            {
                tag.Kind = TagKind.BlockStart;
                index++;
            }
            else if (index < template.Length && template[index] == '/')
            {
                tag.Kind = TagKind.BlockEnd;
                index++;
            }

            int nameEnd = ReadName(template, index);
            if (nameEnd == index || nameEnd >= template.Length)
            {
                return false;
            }
            tag.Name = template.Substring(index, nameEnd - index);
            tag.Value = getValue(tag.Name);
            if (tag.Value == null)
            {
                return false;
            }

            if (template[nameEnd] == '}')
            {
                tag.End = nameEnd + 1;
                return true;
            }

            // A default, which only variables can have.
            if (tag.Kind == TagKind.Variable && template[nameEnd] == '|')
            {
                int close = template.IndexOfAny(s_defaultTextEnd, nameEnd + 1);
                if (close >= 0 && template[close] == '}')
                {
                    tag.DefaultText = template.Substring(nameEnd + 1, close - nameEnd - 1);
                    tag.End = close + 1;
                    return true;
                }
            }
            return false;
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

        // Finds the end tag of the block. The next block tag after the start must be its end, since blocks can't
        // be nested.
        private static bool TryFindBlockEnd(string template, Tag start, Func<string, string> getValue, out Tag end)
        {
            int brace = template.IndexOf('{', start.End);
            while (brace >= 0)
            {
                if (TryReadTag(template, brace, getValue, out end) && end.Kind != TagKind.Variable)
                {
                    return end.Kind == TagKind.BlockEnd && end.Name == start.Name;
                }
                brace = template.IndexOf('{', brace + 1);
            }

            end = default;
            return false;
        }

        // Appends the text before the block, then the block's content if its variable has a value. Returns where
        // to carry on reading.
        private static int AppendBlock(StringBuilder result, string template, int position, Tag start, Tag end, Func<string, string> getValue)
        {
            int startLine = GetLineStart(template, start.Start);
            int endLine = GetLineStart(template, end.Start);
            bool startsLine = IsBlank(template, startLine, start.Start);
            int afterStartLine = GetNextLineIfBlank(template, start.End);
            int afterEndLine = GetNextLineIfBlank(template, end.End);

            // Hidden. A block that takes up whole lines is removed with them, so no empty line is left behind.
            if (start.Value.Length == 0)
            {
                if (startsLine && afterEndLine >= 0)
                {
                    result.Append(template, position, startLine - position);
                    return afterEndLine;
                }
                result.Append(template, position, start.Start - position);
                return end.End;
            }

            // Shown, without the tags. A tag on a line of its own is removed with its line.
            bool startOwnsLine = startsLine && afterStartLine >= 0;
            bool endOwnsLine = IsBlank(template, endLine, end.Start) && afterEndLine >= 0;
            int contentStart = startOwnsLine ? afterStartLine : start.End;
            int contentEnd = endOwnsLine ? endLine : end.Start;

            result.Append(template, position, (startOwnsLine ? startLine : start.Start) - position);
            result.Append(Expand(template.Substring(contentStart, contentEnd - contentStart), getValue));
            return endOwnsLine ? afterEndLine : end.End;
        }

        // Returns the index where the line that holds index starts.
        private static int GetLineStart(string text, int index)
        {
            return index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;
        }

        // Returns true if the text from start up to end is only spaces and tabs.
        private static bool IsBlank(string text, int start, int end)
        {
            for (int index = start; index < end; index++)
            {
                if (text[index] != ' ' && text[index] != '\t')
                {
                    return false;
                }
            }
            return true;
        }

        // If the rest of the line from index is only spaces and tabs, returns where the next line starts, or the
        // end of the text. Otherwise returns -1.
        private static int GetNextLineIfBlank(string text, int index)
        {
            while (index < text.Length && (text[index] == ' ' || text[index] == '\t'))
            {
                index++;
            }

            if (index == text.Length)
            {
                return index;
            }
            if (text[index] == '\n')
            {
                return index + 1;
            }
            if (text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
            {
                return index + 2;
            }
            return -1;
        }
    }
}
