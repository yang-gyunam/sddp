using System.Globalization;
using System.Text;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Sddp.Infrastructure.Services.Content;

/// <summary>
/// Block-style writer for content YAML. Each string value is written in the first representation
/// that the strict reader reads back as exactly the same UTF-16 string: plain (single line),
/// literal block scalar with <c>|-</c>/<c>|</c>/<c>|+</c> (multi-line), otherwise double-quoted.
/// Callers still verify the whole document after writing.
/// With <c>escapeMarkup</c> (YAML embedded in Markdown) no string is written with a raw <c>&lt;</c>,
/// so a value can never form an HTML comment marker.
/// </summary>
public sealed class ContentYamlWriter(bool escapeMarkup = false, bool escapeBackticks = false)
{
    private const int Step = 2;
    private readonly StringBuilder _text = new();

    /// <summary>A double-quoted scalar on one line, read back by the strict reader as <paramref name="value"/>.</summary>
    public static string QuotedScalar(string value, bool escapeMarkup)
    {
        var quoted = Quote(value, escapeMarkup);
        return ReadsBack(" " + quoted, value) ? quoted : throw Unrepresentable("value");
    }

    public void Int(int indent, string key, int value) =>
        Line(indent, $"{key}: {value.ToString(CultureInfo.InvariantCulture)}");

    public void String(int indent, string key, string value) =>
        Line(indent, key + ":" + Scalar(value, indent, key));

    /// <summary>Start of a nested mapping or non-empty list.</summary>
    public void Key(int indent, string key) => Line(indent, key + ":");

    public void EmptyList(int indent, string key) => Line(indent, key + ": []");
    internal void EmptyMap(int indent, string key) => Line(indent, key + ": {}");

    /// <summary>A list item holding a single string.</summary>
    public void ItemString(int dashIndent, string value) =>
        Line(dashIndent, "-" + (Inline(value) ?? throw Unrepresentable("list item")));

    /// <summary>First key of a mapping list item (<c>- key: value</c>); later keys use <c>dashIndent + 2</c>.</summary>
    public void ItemFirstString(int dashIndent, string key, string value) =>
        Line(dashIndent, "- " + key + ":" + Scalar(value, dashIndent + Step, key));

    public override string ToString() => _text.ToString();

    private void Line(int indent, string text) => _text.Append(' ', indent).Append(text).Append('\n');

    private string Scalar(string value, int keyIndent, string key) =>
        (value.Contains('\n') ? Block(value, keyIndent) : Inline(value)) ?? throw Unrepresentable(key);

    private static InvalidDataException Unrepresentable(string key) =>
        new($"Value of '{key}' cannot be represented in YAML (unpaired surrogate).");

    /// <summary>Plain if it reads back unchanged, else double-quoted. Returns text after the colon or dash.</summary>
    private string? Inline(string value)
    {
        if (value.Length > 0 && !RequiresQuoting(value) && Printable(value, allowBreaks: false) && !char.IsWhiteSpace(value[0])
            && !char.IsWhiteSpace(value[^1]) && ReadsBack(" " + value, value))
            return " " + value;
        var quoted = " " + Quote(value, escapeMarkup, escapeBackticks);
        return ReadsBack(quoted, value) ? quoted : null;
    }

    private string? Block(string value, int keyIndent)
    {
        if (!RequiresQuoting(value) && Printable(value, allowBreaks: true))
        {
            var trailing = value.Length - value.TrimEnd('\n').Length;
            var body = value[..^trailing];
            if (body.Length > 0)
            {
                var lines = body.Split('\n');
                var first = lines.First(line => line.Length > 0);
                var header = new StringBuilder(" |");
                if (first[0] == ' ') header.Append(Step);
                if (trailing == 0) header.Append('-');
                else if (trailing > 1) header.Append('+');
                var block = new StringBuilder(header.ToString());
                foreach (var line in lines)
                {
                    block.Append('\n');
                    if (line.Length > 0) block.Append(' ', keyIndent + Step).Append(line);
                }
                for (var i = 1; i < trailing; i++) block.Append('\n');
                var candidate = block.ToString();
                // The block's indentation is relative to its parent, so verify it as a top-level value.
                if (ReadsBack(Reindent(candidate, keyIndent), value)) return candidate;
            }
        }
        var quoted = " " + Quote(value, escapeMarkup, escapeBackticks);
        return ReadsBack(quoted, value) ? quoted : null;
    }

    private bool RequiresQuoting(string value) =>
        (escapeMarkup && value.Contains('<')) || (escapeBackticks && value.Contains('`'));

    private static string Reindent(string block, int keyIndent)
    {
        if (keyIndent == 0) return block;
        var lines = block.Split('\n');
        for (var i = 1; i < lines.Length; i++)
            if (lines[i].Length > 0) lines[i] = lines[i][keyIndent..];
        return string.Join('\n', lines);
    }

    private static bool ReadsBack(string afterColon, string expected)
    {
        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader("v:" + afterColon + "\n"));
            if (stream.Documents.Count != 1 || stream.Documents[0].RootNode is not YamlMappingNode root || root.Children.Count != 1)
                return false;
            var actual = ContentYaml.ReadString(root.Children.Single().Value, "v");
            return string.Equals(actual, expected, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is YamlException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// True when every character may appear unescaped: printable, surrogates only as pairs. With
    /// <paramref name="allowBreaks"/> LF and TAB are allowed (block scalars); CR never is, because a
    /// block scalar normalizes line breaks.
    /// </summary>
    private static bool Printable(string value, bool allowBreaks)
    {
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1])) { i++; continue; }
            if (allowBreaks && c is '\n' or '\t') continue;
            if (NeedsEscape(c)) return false;
        }
        return true;
    }

    // Characters outside the YAML printable set, line separators and the BOM are always escaped.
    private static bool NeedsEscape(char c) =>
        c < 0x20 || c is >= (char)0x7f and <= (char)0x9f || c is (char)0x2028 or (char)0x2029 or (char)0xfeff or (char)0xfffe or (char)0xffff
        || char.IsSurrogate(c);

    internal static string Quote(string value, bool escapeMarkup, bool escapeBackticks = false)
    {
        var text = new StringBuilder(value.Length + 2).Append('"');
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            switch (c)
            {
                case '"': text.Append("\\\""); break;
                case '\\': text.Append("\\\\"); break;
                case '\n': text.Append("\\n"); break;
                case '\r': text.Append("\\r"); break;
                case '\t': text.Append("\\t"); break;
                case '<' when escapeMarkup: text.Append("\\x3C"); break;
                case '`' when escapeBackticks: text.Append("\\x60"); break;
                default:
                    if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
                    {
                        text.Append(c).Append(value[++i]);
                    }
                    else if (NeedsEscape(c))
                    {
                        text.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        text.Append(c);
                    }
                    break;
            }
        }
        return text.Append('"').ToString();
    }
}
