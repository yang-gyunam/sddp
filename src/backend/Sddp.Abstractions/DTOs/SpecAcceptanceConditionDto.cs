namespace Sddp.Abstractions.DTOs;

public sealed record SpecAcceptanceConditionDto(
    Guid Id,
    int Start,
    string Quote,
    string DeclarationIdentity,
    string RuleId,
    string Expected,
    SpecAcceptanceTestDto? Test = null);

public sealed record SpecAcceptanceTestDto(string Target, string Name);
