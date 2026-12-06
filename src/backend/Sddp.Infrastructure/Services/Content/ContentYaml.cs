using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Sddp.Infrastructure.Services.Diagrams;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.RepresentationModel;

namespace Sddp.Infrastructure.Services.Content;

/// <summary>
/// Strict reader for the common content YAML envelope
/// (<c>schemaVersion</c>, <c>kind: sddp.&lt;kind&gt;</c>, <c>source</c>, <c>fields</c>).
/// Strict: one document, unique known keys, no anchors, no null, quoted non-string scalars.
/// </summary>
public static partial class ContentYaml
{
    public const int MaxBytes = 2 * 1024 * 1024;
    public const string UnsupportedSchema = "UNSUPPORTED_SCHEMA";
    private const int MaxDepth = 32;
    private const string Prefix = "tag:yaml.org,2002:";

    /// <summary>
    /// Accept edited text or original file bytes and apply the 2 MiB limit. File bytes reuse the
    /// diagram decoder (BOM detection, strict UTF-8/16/32).
    /// </summary>
    public static string DecodeInput(string? text, string? contentBase64)
    {
        if ((text is null) == (contentBase64 is null))
            throw new InvalidDataException("Provide exactly one of text or contentBase64.");
        if (text?.Length > MaxBytes || contentBase64?.Length > 2800000)
            throw new InvalidDataException("Maximum YAML size is 2 MiB.");
        if (text is null)
        {
            var bytes = Convert.FromBase64String(contentBase64!);
            if (bytes.Length > MaxBytes) throw new InvalidDataException("Maximum YAML size is 2 MiB.");
            text = DiagramFile.Decode(bytes);
        }
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new InvalidDataException("Maximum YAML size is 2 MiB.");
        return text;
    }

    /// <summary>
    /// Parse one document and validate <c>schemaVersion</c> before reading the expected <c>kind</c>.
    /// </summary>
    internal static (int SchemaVersion, StrictMap Root) ReadEnvelope(string yaml, string kind, int supportedVersion, int maxDepth = MaxDepth)
    {
        var root = StrictMap.From(ReadDocument(yaml, maxDepth), "document");
        var version = root.Int("schemaVersion");
        if (version != supportedVersion)
            throw new InvalidDataException($"{UnsupportedSchema}: {kind} schemaVersion {version} is not supported (supported: {supportedVersion}).");
        var actualKind = root.String("kind");
        if (!string.Equals(actualKind, kind, StringComparison.Ordinal))
            throw new InvalidDataException($"Expected kind '{kind}', found '{actualKind}'.");
        return (version, root);
    }

    /// <summary>Parse exactly one strict YAML document (no anchors or aliases, bounded nesting).</summary>
    public static YamlNode ReadDocument(string yaml) => ReadDocument(yaml, MaxDepth);

    internal static YamlNode ReadDocument(string yaml, int maxDepth)
    {
        Prescan(yaml, maxDepth);
        var stream = new YamlStream();
        stream.Load(new StringReader(yaml));
        if (stream.Documents.Count != 1) throw new InvalidDataException("Expected exactly one YAML document.");
        return stream.Documents[0].RootNode;
    }

    // Event pass before building a tree: the parser is iterative, tree loading is recursive.
    private static void Prescan(string yaml, int maxDepth)
    {
        var parser = new Parser(new StringReader(yaml));
        var depth = 0;
        while (parser.MoveNext())
        {
            switch (parser.Current)
            {
                case AnchorAlias alias:
                    throw new YamlException(alias.Start, alias.End, "YAML aliases are not supported.");
                case NodeEvent node when !node.Anchor.IsEmpty:
                    throw new YamlException(node.Start, node.End, "YAML anchors are not supported.");
            }
            if (parser.Current is MappingStart or SequenceStart && ++depth > maxDepth)
                throw new InvalidDataException("YAML is nested too deeply.");
            if (parser.Current is MappingEnd or SequenceEnd) depth--;
        }
    }

    /// <summary>Read a string scalar. Plain scalars that YAML resolves to null, bool, numbers or dates are rejected.</summary>
    internal static string ReadString(YamlNode node, string name)
    {
        if (node is not YamlScalarNode scalar) throw new InvalidDataException($"Expected a string for '{name}'.");
        var value = scalar.Value ?? "";
        if (scalar.Tag.IsEmpty || scalar.Tag.Value == "?")
        {
            if (scalar.Style == ScalarStyle.Plain && NonString().IsMatch(value))
                throw new InvalidDataException($"Expected a string for '{name}', found plain '{Shorten(value)}'. Quote the value.");
            return value;
        }
        if (scalar.Tag.Value is "!" or Prefix + "str") return value;
        throw new InvalidDataException($"Unexpected YAML tag '{scalar.Tag}' for '{name}'.");
    }

    internal static int ReadInt(YamlNode node, string name)
    {
        if (node is not YamlScalarNode scalar
            || !(scalar.Tag.IsEmpty && scalar.Style == ScalarStyle.Plain || !scalar.Tag.IsEmpty && scalar.Tag.Value == Prefix + "int")
            || !IntegerText().IsMatch(scalar.Value ?? "")
            || !int.TryParse(scalar.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            throw new InvalidDataException($"Expected an integer for '{name}'.");
        return value;
    }

    internal static IReadOnlyList<YamlNode> ReadSequence(YamlNode node, string name)
    {
        CheckCollectionTag(node, "seq", name);
        return node is YamlSequenceNode sequence
            ? sequence.Children.ToArray()
            : throw new InvalidDataException($"Expected a list for '{name}'.");
    }

    internal static void CheckCollectionTag(YamlNode node, string tag, string name)
    {
        if (!node.Tag.IsEmpty && node.Tag.Value != "?" && node.Tag.Value != "!" && node.Tag.Value != Prefix + tag)
            throw new InvalidDataException($"Unexpected YAML tag '{node.Tag}' for '{name}'.");
    }

    private static string Shorten(string value) => value.Length <= 20 ? value : value[..20] + "…";

    [GeneratedRegex(@"^[-+]?[0-9]+$", RegexOptions.CultureInvariant)]
    private static partial Regex IntegerText();

    // YAML 1.1 and 1.2 core-schema scalars that are not strings: null, bool, int (incl. octal,
    // hex, binary, sexagesimal), float (incl. inf/nan) and timestamps.
    [GeneratedRegex("""
        ^(?:
          |~|null|Null|NULL
          |y|Y|yes|Yes|YES|n|N|no|No|NO|true|True|TRUE|false|False|FALSE|on|On|ON|off|Off|OFF
          |[-+]?[0-9][0-9_]*
          |[-+]?0[0-7_]+|0o[0-7]+|[-+]?0x[0-9a-fA-F_]+|[-+]?0b[01_]+
          |[-+]?[1-9][0-9_]*(?::[0-5]?[0-9])+(?:\.[0-9_]*)?
          |[-+]?(?:[0-9][0-9_]*\.[0-9_]*|\.[0-9][0-9_]*)(?:[eE][-+]?[0-9]+)?
          |[-+]?[0-9][0-9_]*(?:\.[0-9_]*)?[eE][-+]?[0-9]+
          |[-+]?\.(?:inf|Inf|INF)|\.(?:nan|NaN|NAN)
          |[0-9]{4}-[0-9]{1,2}-[0-9]{1,2}(?:(?:[Tt]|[ \t]+).*)?
        )$
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex NonString();
}

/// <summary>A YAML mapping whose keys are unique plain/quoted strings; tracks which keys were read.</summary>
public sealed class StrictMap
{
    private readonly Dictionary<string, YamlNode> _entries;
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);
    private readonly string _name;

    private StrictMap(string name, Dictionary<string, YamlNode> entries)
    {
        _name = name;
        _entries = entries;
    }

    public static StrictMap From(YamlNode node, string name)
    {
        ContentYaml.CheckCollectionTag(node, "map", name);
        if (node is not YamlMappingNode mapping) throw new InvalidDataException($"Expected a mapping for '{name}'.");
        var entries = new Dictionary<string, YamlNode>(StringComparer.Ordinal);
        foreach (var (key, value) in mapping.Children)
        {
            if (key is not YamlScalarNode) throw new InvalidDataException($"Expected string keys in '{name}'.");
            var text = ContentYaml.ReadString(key, name + " key");
            if (!entries.TryAdd(text, value)) throw new InvalidDataException($"Duplicate key '{text}' in '{name}'.");
        }
        return new StrictMap(name, entries);
    }

    public bool Has(string key) => _entries.ContainsKey(key);

    public string String(string key) => ContentYaml.ReadString(Take(key), Path(key));

    public string? OptionalString(string key) => Has(key) ? String(key) : null;

    public int Int(string key) => ContentYaml.ReadInt(Take(key), Path(key));

    public StrictMap Map(string key) => From(Take(key), Path(key));

    public StrictMap? OptionalMap(string key) => Has(key) ? Map(key) : null;

    public IReadOnlyList<YamlNode> Sequence(string key) => ContentYaml.ReadSequence(Take(key), Path(key));

    public string Path(string key) => _name == "document" ? key : $"{_name}.{key}";

    /// <summary>Reject keys the schema does not define. Call after reading every known key.</summary>
    public void RejectUnknown()
    {
        var unknown = _entries.Keys.Where(key => !_read.Contains(key)).ToArray();
        if (unknown.Length > 0)
            throw new InvalidDataException($"Unknown key '{Path(unknown[0])}'.");
    }

    internal YamlNode Take(string key)
    {
        if (!_entries.TryGetValue(key, out var node)) throw new InvalidDataException($"Missing key '{Path(key)}'.");
        _read.Add(key);
        return node;
    }
}
