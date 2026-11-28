using Sddp.Diagnostics;

namespace Sddp.Abstractions.Interfaces;

/// <summary>
/// Sends server-side error reports to the configured diagnostics service. The Free edition
/// registers no implementation, so callers resolve it optionally.
/// </summary>
public interface IErrorReporterClient
{
    /// <summary>
    /// Accepts the report into an in-memory queue. Delivery is not guaranteed.
    /// Throws ErrorReportUnavailableException while disabled, full or shutting down.
    /// </summary>
    Task ReportAsync(ErrorReportPayload payload, CancellationToken cancellationToken = default);
}

/// <summary>
/// Error report payload sent to the diagnostics service.
/// </summary>
public record ErrorReportPayload
{
    public required string Source { get; init; }
    public string Severity { get; init; } = "ERROR";
    public required string ErrorType { get; init; }
    public required string Message { get; init; }
    public string? StackTrace { get; init; }
    public string? RequestMethod { get; init; }
    public string? RequestPath { get; init; }
    public int? StatusCode { get; init; }
    public string? CorrelationId { get; init; }
    public string? UserId { get; init; }
    public string? TenantId { get; init; }

    /// <summary>
    /// Where the browser was when it failed. Only meaningful for reports relayed from a client;
    /// server-side reports leave it null.
    /// </summary>
    public string? PageUrl { get; init; }

    /// <summary>
    /// Which part of the UI failed, as the browser understood it.
    /// </summary>
    public string? Component { get; init; }

    /// <summary>Mask values before queueing, preserving the technical details used for diagnosis.</summary>
    public ErrorReportPayload ForDiagnostics() => this with
    {
        ErrorType = DiagnosticMask.Text(ErrorType, 200)!,
        Severity = Severity is "CRITICAL" or "WARNING" or "INFO" ? Severity : "ERROR",
        Message = DiagnosticMask.Text(Message, 4000)!,
        StackTrace = DiagnosticMask.Text(StackTrace, 16000),
        RequestPath = DiagnosticMask.Url(RequestPath, 500),
        PageUrl = DiagnosticMask.Url(PageUrl),
        Component = DiagnosticMask.Text(Component, 200),
        CorrelationId = Guid.TryParse(CorrelationId, out var correlation) ? correlation.ToString("N") : null,
        UserId = Guid.TryParse(UserId, out var user) ? user.ToString("D") : null,
        TenantId = Guid.TryParse(TenantId, out var tenant) ? tenant.ToString("D") : null,
        RequestMethod = RequestMethod is "GET" or "POST" or "PUT" or "PATCH" or "DELETE" or "HEAD" or "OPTIONS" ? RequestMethod : null,
        StatusCode = StatusCode is >= 100 and <= 599 ? StatusCode : null
    };

}

public sealed class ErrorReportUnavailableException() : Exception("Error reporting queue is unavailable.");
