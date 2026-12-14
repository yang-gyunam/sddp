using System.Collections.Frozen;
using System.Text.RegularExpressions;

namespace Sddp.Application.Features.ProjectSearch;

/// <summary>
/// The time zone a browser reports, as the name the database knows. Browsers still report the
/// former name of a few zones, and a database image can ship without those links.
/// </summary>
public static class ProjectActivityTimeZone
{
    public const string Utc = "UTC";

    // Former names browsers report for the zone of the device, mapped to the current IANA name.
    private static readonly FrozenDictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Africa/Asmera"] = "Africa/Asmara",
        ["America/Buenos_Aires"] = "America/Argentina/Buenos_Aires",
        ["America/Catamarca"] = "America/Argentina/Catamarca",
        ["America/Coral_Harbour"] = "America/Atikokan",
        ["America/Cordoba"] = "America/Argentina/Cordoba",
        ["America/Godthab"] = "America/Nuuk",
        ["America/Indianapolis"] = "America/Indiana/Indianapolis",
        ["America/Jujuy"] = "America/Argentina/Jujuy",
        ["America/Louisville"] = "America/Kentucky/Louisville",
        ["America/Mendoza"] = "America/Argentina/Mendoza",
        ["America/Santa_Isabel"] = "America/Tijuana",
        ["Asia/Calcutta"] = "Asia/Kolkata",
        ["Asia/Chongqing"] = "Asia/Shanghai",
        ["Asia/Harbin"] = "Asia/Shanghai",
        ["Asia/Katmandu"] = "Asia/Kathmandu",
        ["Asia/Rangoon"] = "Asia/Yangon",
        ["Asia/Saigon"] = "Asia/Ho_Chi_Minh",
        ["Atlantic/Faeroe"] = "Atlantic/Faroe",
        ["Australia/Currie"] = "Australia/Hobart",
        ["Europe/Kiev"] = "Europe/Kyiv",
        ["Europe/Uzhgorod"] = "Europe/Kyiv",
        ["Europe/Zaporozhye"] = "Europe/Kyiv",
        ["Pacific/Enderbury"] = "Pacific/Kanton",
        ["Pacific/Ponape"] = "Pacific/Pohnpei",
        ["Pacific/Truk"] = "Pacific/Chuuk",
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // Area/Location with an optional third part, or the two names browsers report for a device on
    // universal time. An abbreviation or a POSIX offset has another shape.
    // \z, not $: $ also matches before a final line feed.
    // A shared instance, like the search lexer, keeps the assembly identical across staging paths.
    private static readonly Regex Name = new(@"^(UTC|GMT|[A-Z][A-Za-z_]+(/[A-Za-z0-9_+\-]+){1,2})\z", RegexOptions.CultureInvariant);

    /// <summary>The current name for a well-formed zone name; null for any other text.</summary>
    public static string? Canonical(string? name) =>
        name is { Length: <= 64 } && Name.IsMatch(name) ? Renamed.GetValueOrDefault(name, name) : null;
}
