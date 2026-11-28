using System.Text.Json;
using Sddp.Abstractions.DTOs;
using Sddp.Abstractions.Exceptions;

namespace Sddp.Domain.Entities;

public static class SpecAcceptanceConditions
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public static SpecAcceptanceConditionDto[] Read(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<SpecAcceptanceConditionDto[]>(json, Json) ?? [];

    public static string? Write(string? markdown, IReadOnlyList<SpecAcceptanceConditionDto> conditions)
    {
        if (conditions.Count == 0) return null;
        if (conditions.Count > 30 || conditions.Any(condition => !Valid(markdown, condition)) ||
            conditions.Select(condition => condition.Id).Distinct().Count() != conditions.Count)
            throw new SddpException("VALIDATION_ERROR",
                "Provide distinct conditions with an exact quote from Acceptance Criteria and valid declaration and rule inputs.");

        return JsonSerializer.Serialize(conditions, Json);
    }

    private static bool Valid(string? markdown, SpecAcceptanceConditionDto? condition)
    {
        if (condition is null || condition.Id == Guid.Empty || condition.Start < 0 ||
            !ValidInput(condition.Quote, 2048, allowLineBreaks: true) || markdown is null ||
            condition.Start > markdown.Length - condition.Quote.Length ||
            !markdown.AsSpan(condition.Start, condition.Quote.Length).SequenceEqual(condition.Quote) ||
            !ValidInput(condition.DeclarationIdentity, 4096) || !ValidInput(condition.Expected, 128) ||
            condition.Test is { } test && (!ValidInput(test.Target, 80) ||
                !test.Target.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
                !ValidInput(test.Name, 512) || !test.Name.Contains('.')))
            return false;

        return condition.RuleId switch
        {
            "accessibility-equals" => condition.Expected is "Public" or "Private" or "Protected"
                or "Internal" or "ProtectedOrInternal" or "ProtectedAndInternal" or "NotApplicable",
            "method-return-type-equals" => condition.Expected is { Length: 66 } value &&
                value.StartsWith("t:", StringComparison.Ordinal) &&
                !value.AsSpan(2).ContainsAnyExcept("0123456789abcdef"),
            _ => false
        };
    }

    private static bool ValidInput(string? value, int limit, bool allowLineBreaks = false) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= limit &&
        (allowLineBreaks || (value == value.Trim() && !value.Any(char.IsControl)));
}
