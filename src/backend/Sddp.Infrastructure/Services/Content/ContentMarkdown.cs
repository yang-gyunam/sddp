using System.Text;
using System.Text.RegularExpressions;

namespace Sddp.Infrastructure.Services.Content;

public enum MarkdownSectionKind
{
    /// <summary>The value is written as-is between the markers.</summary>
    Raw,

    /// <summary>The value is YAML between the markers (lists, or strings that contain a marker prefix).</summary>
    Yaml,
}

public sealed record MarkdownSection(string Key, MarkdownSectionKind Kind, string Text);

/// <summary>An exported content Markdown file split into front matter, marked sections and display text.</summary>
public sealed class ContentMarkdownDocument
{
    public required string FrontMatter { get; init; }

    /// <summary>Sections in file order.</summary>
    public required IReadOnlyList<MarkdownSection> Sections { get; init; }

    /// <summary>Display text before each section (same index), and after the last one (last index).</summary>
    public required IReadOnlyList<string> Outside { get; init; }

    /// <summary>At least one section marker line ends with CRLF (the file was converted after export).</summary>
    public required bool CrlfConverted { get; init; }

    public MarkdownSection Section(string key) =>
        Sections.SingleOrDefault(s => s.Key == key) ?? throw new InvalidDataException($"Missing section '{key}'.");
}

/// <summary>
/// Marked content Markdown: YAML front matter, then display text with sections delimited by
/// whole-line markers <c>&lt;!-- sddp:begin KEY --&gt;</c>, <c>&lt;!-- sddp:begin-yaml KEY --&gt;</c>
/// and <c>&lt;!-- sddp:end KEY --&gt;</c>. Only front matter and sections are read; display text is
/// compared with a regenerated file to report ignored edits.
/// </summary>
public static partial class ContentMarkdown
{
    public const string MarkerPrefix = "<!-- sddp:";

    /// <summary>Text derived from a value for display only: it can never form a marker or break a table cell.</summary>
    public static string Display(string value) =>
        value.Replace("<", "&lt;", StringComparison.Ordinal).Replace("|", "\\|", StringComparison.Ordinal)
            .Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ');

    public static ContentMarkdownDocument Read(string text)
    {
        if (text.StartsWith('\uFEFF')) text = text[1..];
        var (frontMatter, bodyStart) = FrontMatter(text);
        var sections = new List<MarkdownSection>();
        var outside = new List<string>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var crlf = false;
        var segmentStart = bodyStart;
        var lineNumber = 1;
        var countedThrough = 0;
        (string Key, MarkdownSectionKind Kind, int ContentStart, string Terminator)? open = null;

        for (var at = text.IndexOf(MarkerPrefix, bodyStart, StringComparison.Ordinal); at >= 0;
             at = text.IndexOf(MarkerPrefix, at + MarkerPrefix.Length, StringComparison.Ordinal))
        {
            lineNumber += text.AsSpan(countedThrough, at - countedThrough).Count('\n');
            countedThrough = at;
            if (at > 0 && text[at - 1] != '\n')
                throw new InvalidDataException($"Line {lineNumber}: SDDP markers must start a line.");
            var lineEnd = text.IndexOf('\n', at);
            var line = text[at..(lineEnd < 0 ? text.Length : lineEnd)];
            if (line.EndsWith('\r')) line = line[..^1];
            var match = Marker().Match(line);
            if (!match.Success)
                throw new InvalidDataException($"Line {lineNumber}: unexpected SDDP marker '{Shorten(line)}'.");
            var verb = match.Groups[1].Value;
            var key = match.Groups[2].Value;

            if (verb == "end")
            {
                if (open is not { } section || section.Key != key)
                    throw new InvalidDataException($"Line {lineNumber}: end marker for '{key}' has no matching begin.");
                var content = text[section.ContentStart..at];
                string value;
                if (content.Length == 0) value = "";
                else if (content.EndsWith(section.Terminator, StringComparison.Ordinal)) value = content[..^section.Terminator.Length];
                else if (content.EndsWith('\n')) value = content[..^1];
                else throw new InvalidDataException($"Line {lineNumber}: the end marker of '{key}' must start a new line.");
                sections.Add(new MarkdownSection(key, section.Kind, value));
                open = null;
                segmentStart = lineEnd < 0 ? text.Length : lineEnd + 1;
                continue;
            }

            if (open is not null)
                throw new InvalidDataException($"Line {lineNumber}: section '{key}' starts inside section '{open.Value.Key}'.");
            if (!keys.Add(key))
                throw new InvalidDataException($"Line {lineNumber}: section '{key}' appears more than once.");
            if (lineEnd < 0)
                throw new InvalidDataException($"Line {lineNumber}: section '{key}' is not closed.");
            var terminator = text[lineEnd - 1] == '\r' ? "\r\n" : "\n";
            crlf |= terminator == "\r\n";
            outside.Add(text[segmentStart..at]);
            open = (key, verb == "begin" ? MarkdownSectionKind.Raw : MarkdownSectionKind.Yaml, lineEnd + 1, terminator);
        }

        if (open is { } unclosed) throw new InvalidDataException($"Section '{unclosed.Key}' is not closed.");
        outside.Add(text[segmentStart..]);
        return new ContentMarkdownDocument { FrontMatter = frontMatter, Sections = sections, Outside = outside, CrlfConverted = crlf };
    }

    /// <summary>
    /// Diagnostics for display text that differs from a file regenerated from the decoded content.
    /// Line endings are compared as LF.
    /// </summary>
    public static IReadOnlyList<string> IgnoredChanges(ContentMarkdownDocument input, ContentMarkdownDocument regenerated)
    {
        var diagnostics = new List<string>();
        if (input.CrlfConverted)
            diagnostics.Add("Line endings in the file were converted to CRLF; multi-line values may now contain CRLF.");
        if (!input.Sections.Select(s => s.Key).SequenceEqual(regenerated.Sections.Select(s => s.Key)))
        {
            diagnostics.Add("Sections were reordered; the order and the text around them are ignored.");
            return diagnostics;
        }
        for (var i = 0; i < input.Outside.Count; i++)
        {
            if (Lf(input.Outside[i]) == Lf(regenerated.Outside[i])) continue;
            diagnostics.Add(i < input.Sections.Count
                ? $"Text before the '{input.Sections[i].Key}' section was edited; it is not imported."
                : "Text after the last section was edited; it is not imported.");
        }
        return diagnostics;
    }

    private static string Lf(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static (string FrontMatter, int BodyStart) FrontMatter(string text)
    {
        var first = FirstLineEnd(text, 0);
        if (first is not { } open || text[..open.ContentEnd] != "---")
            throw new InvalidDataException("Expected an SDDP export: the file must start with a '---' front matter line.");
        for (var start = open.Next; start < text.Length;)
        {
            var line = FirstLineEnd(text, start);
            var end = line?.ContentEnd ?? text.Length;
            if (text[start..end] == "---")
                return (text[open.Next..start], line?.Next ?? text.Length);
            start = line?.Next ?? text.Length;
        }
        throw new InvalidDataException("The front matter is not closed with a '---' line.");
    }

    // ContentEnd excludes "\r\n" or "\n"; Next is the start of the following line.
    private static (int ContentEnd, int Next)? FirstLineEnd(string text, int start)
    {
        var lf = text.IndexOf('\n', start);
        if (lf < 0) return null;
        return (lf > start && text[lf - 1] == '\r' ? lf - 1 : lf, lf + 1);
    }

    private static string Shorten(string value) => value.Length <= 60 ? value : value[..60] + "…";

    [GeneratedRegex(@"^<!-- sddp:(begin|begin-yaml|end) ([A-Za-z][A-Za-z0-9]*) -->$", RegexOptions.CultureInvariant)]
    private static partial Regex Marker();
}

/// <summary>Writes marked content Markdown. Every byte outside front matter and sections is display text.</summary>
public sealed class ContentMarkdownWriter
{
    private readonly StringBuilder _text = new();

    public void FrontMatter(string yaml)
    {
        if (yaml.Contains(ContentMarkdown.MarkerPrefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Front matter must be written with markup escaping.");
        _text.Append("---\n").Append(yaml).Append("---\n");
    }

    /// <summary>Display text. Callers build it with <see cref="ContentMarkdown.Display"/> from values.</summary>
    public void Text(string markdown)
    {
        if (markdown.Contains(ContentMarkdown.MarkerPrefix, StringComparison.Ordinal))
            throw new InvalidOperationException("Display text must not contain an SDDP marker.");
        _text.Append(markdown);
    }

    /// <summary>A string field: raw when possible, otherwise a double-quoted YAML scalar with markup escaped.</summary>
    public void Field(string key, string value)
    {
        if (value.Contains(ContentMarkdown.MarkerPrefix, StringComparison.Ordinal))
            Yaml(key, ContentYamlWriter.QuotedScalar(value, escapeMarkup: true));
        else
            Section("begin", key, value);
    }

    /// <summary>A YAML section. The YAML must have been written with markup escaping.</summary>
    public void Yaml(string key, string yaml)
    {
        if (yaml.Contains('<'))
            throw new InvalidOperationException("YAML sections must be written with markup escaping.");
        Section("begin-yaml", key, yaml.EndsWith('\n') ? yaml[..^1] : yaml);
    }

    public override string ToString() => _text.ToString();

    private void Section(string verb, string key, string body) =>
        _text.Append("<!-- sddp:").Append(verb).Append(' ').Append(key).Append(" -->\n")
            .Append(body).Append("\n<!-- sddp:end ").Append(key).Append(" -->\n");
}
