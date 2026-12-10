using System;
using System.Text;
using System.Text.RegularExpressions;

namespace ThePlanetVRafter.Core
{
    /// <summary>
    /// Converts the small Markdown subset used by GitHub release notes into
    /// TextMeshPro rich text. Headings, bullet lists, inline code, bold and links
    /// are supported; unknown constructs degrade to readable plain text.
    /// </summary>
    internal static class ChangelogMarkdown
    {
        private static readonly Regex s_Image = new Regex(@"!\[([^\]]*)\]\(([^)]+)\)", RegexOptions.Compiled);
        private static readonly Regex s_Link = new Regex(@"\[([^\]]+)\]\(([^)]+)\)", RegexOptions.Compiled);
        private static readonly Regex s_InlineCode = new Regex(@"`([^`\n]+)`", RegexOptions.Compiled);
        private static readonly Regex s_BoldAsterisk = new Regex(@"\*\*(.+?)\*\*", RegexOptions.Compiled);
        private static readonly Regex s_BoldUnderscore = new Regex(@"__(.+?)__", RegexOptions.Compiled);
        private static readonly Regex s_ItalicAsterisk = new Regex(@"(?<!\*)\*(?!\*)([^*\n]+?)\*(?!\*)", RegexOptions.Compiled);
        private static readonly Regex s_Strike = new Regex(@"~~(.+?)~~", RegexOptions.Compiled);

        public static string ToTmp(string? markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown))
                return string.Empty;

            string normalized = markdown!
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Replace('\t', ' ');

            var output = new StringBuilder(normalized.Length + 128);
            var block = new StringBuilder(256);
            string blockPrefix = string.Empty;
            bool inCodeBlock = false;
            bool lastWasBlank = true;

            void FlushBlock()
            {
                if (block.Length == 0)
                    return;

                string text = Inline(block.ToString().Trim());
                if (text.Length > 0)
                {
                    output.Append(blockPrefix).Append(text).Append('\n');
                    lastWasBlank = false;
                }

                block.Clear();
                blockPrefix = string.Empty;
            }

            void AppendBlank()
            {
                if (!lastWasBlank)
                {
                    output.Append('\n');
                    lastWasBlank = true;
                }
            }

            string[] lines = normalized.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string rawLine = lines[i].TrimEnd();
                string trimmed = rawLine.Trim();

                if (inCodeBlock)
                {
                    if (trimmed.StartsWith("```", StringComparison.Ordinal))
                    {
                        FlushBlock();
                        inCodeBlock = false;
                    }
                    else if (trimmed.Length > 0)
                    {
                        FlushBlock();
                        output.Append("<color=#9FB3C8>").Append(EscapeTags(rawLine)).Append("</color>\n");
                        lastWasBlank = false;
                    }
                    continue;
                }

                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    FlushBlock();
                    inCodeBlock = true;
                    continue;
                }

                if (trimmed.Length == 0)
                {
                    FlushBlock();
                    AppendBlank();
                    continue;
                }

                if (IsHorizontalRule(trimmed))
                {
                    FlushBlock();
                    continue;
                }

                if (trimmed[0] == '#')
                {
                    FlushBlock();
                    int level = 0;
                    while (level < trimmed.Length && trimmed[level] == '#')
                        level++;

                    string heading = trimmed.Substring(level).Trim();
                    if (heading.Length == 0)
                        continue;

                    if (level <= 2)
                    {
                        output.Append("<size=22><b><color=#7FE9FF>")
                              .Append(Inline(heading.ToUpperInvariant()))
                              .Append("</color></b></size>\n");
                    }
                    else if (level == 3)
                    {
                        output.Append("<b><color=#A9E9FF>")
                              .Append(Inline(heading.ToUpperInvariant()))
                              .Append("</color></b>\n");
                    }
                    else
                    {
                        output.Append("<b><color=#C6EEFF>")
                              .Append(Inline(heading))
                              .Append("</color></b>\n");
                    }

                    lastWasBlank = false;
                    continue;
                }

                if (TryBullet(rawLine, trimmed, out int indent, out string bulletText))
                {
                    FlushBlock();
                    blockPrefix = indent >= 2 ? "    • " : "• ";
                    block.Append(bulletText);
                    continue;
                }

                if (TryNumbered(trimmed, out string numberedText))
                {
                    FlushBlock();
                    blockPrefix = "• ";
                    block.Append(numberedText);
                    continue;
                }

                if (trimmed[0] == '>')
                {
                    FlushBlock();
                    blockPrefix = "› ";
                    block.Append(trimmed.Substring(1).Trim());
                    continue;
                }

                if (trimmed[0] == '|')
                {
                    FlushBlock();
                    string cells = trimmed.Trim('|').Replace("|", "   ");
                    output.Append(Inline(cells.Trim())).Append('\n');
                    lastWasBlank = false;
                    continue;
                }

                // Plain paragraph line, or a wrapped continuation of the current bullet.
                if (block.Length > 0)
                {
                    block.Append(' ');
                }
                else
                {
                    blockPrefix = string.Empty;
                }
                block.Append(trimmed);
            }

            FlushBlock();
            return output.ToString().TrimEnd();
        }

        private static bool TryBullet(string rawLine, string trimmed, out int indent, out string text)
        {
            indent = 0;
            while (indent < rawLine.Length && rawLine[indent] == ' ')
                indent++;

            if (trimmed.Length >= 2 &&
                (trimmed[0] == '-' || trimmed[0] == '*' || trimmed[0] == '+') &&
                (trimmed[1] == ' ' || trimmed[1] == '\t'))
            {
                text = trimmed.Substring(2).Trim();
                return true;
            }

            text = string.Empty;
            return false;
        }

        private static bool TryNumbered(string trimmed, out string text)
        {
            int i = 0;
            while (i < trimmed.Length && char.IsDigit(trimmed[i]))
                i++;

            if (i > 0 && i + 1 < trimmed.Length && (trimmed[i] == '.' || trimmed[i] == ')') && trimmed[i + 1] == ' ')
            {
                text = trimmed.Substring(i + 2).Trim();
                return true;
            }

            text = string.Empty;
            return false;
        }

        private static bool IsHorizontalRule(string trimmed)
        {
            if (trimmed.Length < 3)
                return false;

            char c = trimmed[0];
            if (c != '-' && c != '*' && c != '_')
                return false;

            for (int i = 0; i < trimmed.Length; i++)
            {
                if (trimmed[i] == ' ')
                    continue;
                if (trimmed[i] != c)
                    return false;
            }

            return true;
        }

        private static string Inline(string text)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            // TMP treats angle brackets as markup, so neutralize raw HTML first.
            text = EscapeTags(text);

            // Images and links collapse to their human-readable label.
            text = s_Image.Replace(text, "$1");
            text = s_Link.Replace(text, "$1");

            // Inline code before emphasis so `**` inside code stays literal.
            text = s_InlineCode.Replace(text, "<color=#8FD6FF>$1</color>");

            text = s_BoldAsterisk.Replace(text, "<b>$1</b>");
            text = s_BoldUnderscore.Replace(text, "<b>$1</b>");
            text = s_ItalicAsterisk.Replace(text, "<i>$1</i>");
            text = s_Strike.Replace(text, "<s>$1</s>");

            // Honour the most common Markdown backslash escapes.
            return text
                .Replace("\\*", "*")
                .Replace("\\_", "_")
                .Replace("\\`", "`")
                .Replace("\\[", "[")
                .Replace("\\]", "]");
        }

        private static string EscapeTags(string text)
        {
            if (text.IndexOf('<') < 0 && text.IndexOf('>') < 0)
                return text;

            return text.Replace('<', '‹').Replace('>', '›');
        }
    }
}
