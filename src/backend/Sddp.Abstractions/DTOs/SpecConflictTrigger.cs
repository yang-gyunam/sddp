namespace Sddp.Abstractions.DTOs;

/// <summary>
/// Why a specification was written, passed to <see cref="Interfaces.IAnalysisTriggerService.TriggerSpecConflictAsync"/>.
/// A shared contract: Spec commands raise it in both editions; only an installed AI module acts on it.
/// </summary>
public sealed record SpecConflictTrigger(string Kind, DateTimeOffset? OccurredAt, string[] ChangedFields, Guid? CorrelationId = null);
