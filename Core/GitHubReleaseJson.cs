using System;
using System.Collections.Generic;
using System.Text;

namespace ThePlanetVRafter.Core
{
    /// <summary>
    /// One entry of the GitHub releases array, reduced to the raw fields the
    /// changelog needs before version filtering.
    /// </summary>
    internal readonly struct RawRelease
    {
        public readonly string Tag;
        public readonly string Body;
        public readonly string HtmlUrl;
        public readonly bool Draft;
        public readonly bool Prerelease;

        public RawRelease(string tag, string body, string htmlUrl, bool draft, bool prerelease)
        {
            Tag = tag ?? string.Empty;
            Body = body ?? string.Empty;
            HtmlUrl = htmlUrl ?? string.Empty;
            Draft = draft;
            Prerelease = prerelease;
        }
    }

    /// <summary>
    /// Minimal JSON reader for the GitHub releases response (a top-level array of
    /// objects). Unity's JsonUtility cannot read a top-level array without wrapping,
    /// and release bodies contain arbitrary escaped text, so this walks the document
    /// directly, keeps only the fields the changelog needs, and skips everything else
    /// (assets, author, reactions, ...).
    /// </summary>
    internal static class GitHubReleaseJson
    {
        public static bool TryParseReleaseArray(string? json, List<RawRelease> output)
        {
            output.Clear();
            if (string.IsNullOrWhiteSpace(json))
                return false;

            var reader = new Reader(json!.TrimStart('\uFEFF'));
            return reader.TryReadReleaseArray(output);
        }

        private sealed class Reader
        {
            private const int MaxDepth = 64;

            private readonly string _s;
            private int _i;

            public Reader(string s)
            {
                _s = s;
                _i = 0;
            }

            public bool TryReadReleaseArray(List<RawRelease> output)
            {
                SkipWhitespace();
                if (!TryConsume('['))
                    return false;

                SkipWhitespace();
                if (TryConsume(']'))
                    return true;

                while (true)
                {
                    SkipWhitespace();
                    if (Peek() != '{' || !TryReadReleaseObject(out RawRelease release))
                        return false;

                    output.Add(release);

                    SkipWhitespace();
                    if (TryConsume(','))
                        continue;
                    if (TryConsume(']'))
                        return true;
                    return false;
                }
            }

            private bool TryReadReleaseObject(out RawRelease release)
            {
                release = default;
                if (!TryConsume('{'))
                    return false;

                string tag = string.Empty;
                string body = string.Empty;
                string htmlUrl = string.Empty;
                bool draft = false;
                bool prerelease = false;

                SkipWhitespace();
                if (TryConsume('}'))
                {
                    release = new RawRelease(tag, body, htmlUrl, draft, prerelease);
                    return true;
                }

                while (true)
                {
                    SkipWhitespace();
                    if (!TryReadString(out string key))
                        return false;

                    SkipWhitespace();
                    if (!TryConsume(':'))
                        return false;
                    SkipWhitespace();

                    switch (key)
                    {
                        case "tag_name":
                            if (!TryReadStringOrNull(out tag))
                                return false;
                            break;
                        case "body":
                            if (!TryReadStringOrNull(out body))
                                return false;
                            break;
                        case "html_url":
                            if (!TryReadStringOrNull(out htmlUrl))
                                return false;
                            break;
                        case "draft":
                            if (!TryReadBool(out draft))
                                return false;
                            break;
                        case "prerelease":
                            if (!TryReadBool(out prerelease))
                                return false;
                            break;
                        default:
                            if (!SkipValue(0))
                                return false;
                            break;
                    }

                    SkipWhitespace();
                    if (TryConsume(','))
                        continue;
                    if (TryConsume('}'))
                    {
                        release = new RawRelease(tag, body, htmlUrl, draft, prerelease);
                        return true;
                    }
                    return false;
                }
            }

            private bool TryReadStringOrNull(out string value)
            {
                if (Peek() == 'n')
                {
                    value = string.Empty;
                    return TryReadLiteral("null");
                }

                return TryReadString(out value);
            }

            private bool TryReadBool(out bool value)
            {
                value = false;
                if (Peek() == 't')
                {
                    if (!TryReadLiteral("true"))
                        return false;
                    value = true;
                    return true;
                }

                return TryReadLiteral("false");
            }

            private bool TryReadString(out string value)
            {
                value = string.Empty;
                if (!TryConsume('"'))
                    return false;

                var sb = new StringBuilder(64);
                while (_i < _s.Length)
                {
                    char c = _s[_i++];
                    if (c == '"')
                    {
                        value = sb.ToString();
                        return true;
                    }

                    if (c != '\\')
                    {
                        sb.Append(c);
                        continue;
                    }

                    if (_i >= _s.Length)
                        return false;

                    char escape = _s[_i++];
                    switch (escape)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (!TryReadHex4(out int code))
                                return false;
                            sb.Append((char)code);
                            break;
                        default:
                            return false;
                    }
                }

                return false;
            }

            private bool TryReadHex4(out int value)
            {
                value = 0;
                if (_i + 4 > _s.Length)
                    return false;

                for (int n = 0; n < 4; n++)
                {
                    char c = _s[_i++];
                    int digit;
                    if (c >= '0' && c <= '9') digit = c - '0';
                    else if (c >= 'a' && c <= 'f') digit = c - 'a' + 10;
                    else if (c >= 'A' && c <= 'F') digit = c - 'A' + 10;
                    else return false;

                    value = (value << 4) | digit;
                }

                return true;
            }

            private bool TryReadLiteral(string literal)
            {
                if (_i + literal.Length > _s.Length)
                    return false;

                for (int n = 0; n < literal.Length; n++)
                {
                    if (_s[_i + n] != literal[n])
                        return false;
                }

                _i += literal.Length;
                return true;
            }

            private bool SkipValue(int depth)
            {
                if (depth > MaxDepth)
                    return false;

                SkipWhitespace();
                char c = Peek();

                if (c == '"')
                    return TryReadString(out _);
                if (c == '{')
                    return SkipObject(depth + 1);
                if (c == '[')
                    return SkipArray(depth + 1);
                if (c == 't' || c == 'f' || c == 'n')
                    return SkipLiteralValue();
                return SkipNumber();
            }

            private bool SkipObject(int depth)
            {
                if (!TryConsume('{'))
                    return false;

                SkipWhitespace();
                if (TryConsume('}'))
                    return true;

                while (true)
                {
                    SkipWhitespace();
                    if (!TryReadString(out _))
                        return false;

                    SkipWhitespace();
                    if (!TryConsume(':'))
                        return false;

                    if (!SkipValue(depth))
                        return false;

                    SkipWhitespace();
                    if (TryConsume(','))
                        continue;
                    if (TryConsume('}'))
                        return true;
                    return false;
                }
            }

            private bool SkipArray(int depth)
            {
                if (!TryConsume('['))
                    return false;

                SkipWhitespace();
                if (TryConsume(']'))
                    return true;

                while (true)
                {
                    if (!SkipValue(depth))
                        return false;

                    SkipWhitespace();
                    if (TryConsume(','))
                        continue;
                    if (TryConsume(']'))
                        return true;
                    return false;
                }
            }

            private bool SkipLiteralValue()
            {
                char c = Peek();
                if (c == 't') return TryReadLiteral("true");
                if (c == 'f') return TryReadLiteral("false");
                return TryReadLiteral("null");
            }

            private bool SkipNumber()
            {
                int start = _i;
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if ((c >= '0' && c <= '9') || c == '-' || c == '+' || c == '.' || c == 'e' || c == 'E')
                    {
                        _i++;
                        continue;
                    }
                    break;
                }

                // A number must consume at least one character.
                return _i > start;
            }

            private void SkipWhitespace()
            {
                while (_i < _s.Length)
                {
                    char c = _s[_i];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r')
                    {
                        _i++;
                        continue;
                    }
                    break;
                }
            }

            private bool TryConsume(char expected)
            {
                if (_i >= _s.Length || _s[_i] != expected)
                    return false;

                _i++;
                return true;
            }

            private char Peek()
            {
                return _i < _s.Length ? _s[_i] : '\0';
            }
        }
    }
}
