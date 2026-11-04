using System.Text;

namespace AdaptiveReader.Core.Library;

/// <summary>Text normalisation from MVP_SPEC S1. Pure and idempotent.</summary>
public static class TextNormalizer
{
    /// <summary>
    /// Removes BOM characters, converts <c>\r\n</c> and <c>\r</c> to <c>\n</c>, turns tabs and non-breaking
    /// spaces (U+00A0, U+202F) into regular spaces, removes trailing whitespace from every line, and removes
    /// leading and trailing blank lines. Indentation and internal spacing are kept.
    /// </summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            switch (c)
            {
                case '﻿':
                    break;
                case '\t':
                case ' ':
                case ' ':
                    builder.Append(' ');
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        var lines = builder.ToString().Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = lines[i].TrimEnd();
        }

        return string.Join('\n', lines).Trim('\n');
    }

    /// <summary>Replaces every run of whitespace (including line breaks) with one space and trims both ends.</summary>
    public static string CollapseWhitespace(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        var pendingSpace = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(c);
        }

        return builder.ToString();
    }
}
