using System.Text.Json;

namespace Sddp.Api.Services;

/// <summary>A request for a host backup or verification of a completed generation.</summary>
public sealed record QueueRecoveryJobRequest(Guid Id, string Kind, Guid? GenerationId);

/// <summary>The public state of an installation backup job and its generation.</summary>
public sealed record RecoveryJobResponse(
    Guid Id, string Kind, Guid GenerationId, DateTimeOffset RequestedAt, string State,
    DateTimeOffset? StartedAt = null, DateTimeOffset? FinishedAt = null, string? Failure = null);

public interface IRecoveryJobQueue
{
    bool Configured { get; }
    bool IsOperator(Guid userId, Guid tenantId);
    Task<IReadOnlyList<RecoveryJobResponse>> ListAsync(CancellationToken cancellationToken);
    Task<RecoveryJobResponse?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<RecoveryJobResponse?> EnqueueAsync(QueueRecoveryJobRequest request, CancellationToken cancellationToken);
}

public sealed class RecoveryJobQueue(IConfiguration configuration, ILogger<RecoveryJobQueue> logger) : IRecoveryJobQueue
{
    private const int RecordLimit = 4096;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string? _directory = configuration["RecoveryJobs:Directory"];
    private readonly Guid _operatorId = ParseId(configuration["RecoveryJobs:OperatorId"]);
    private readonly Guid _tenantId = ParseId(configuration["RecoveryJobs:OperatorTenantId"]);

    public bool Configured =>
        _directory is not null && Path.IsPathFullyQualified(_directory) &&
        _operatorId != Guid.Empty && _tenantId != Guid.Empty;

    public bool IsOperator(Guid userId, Guid tenantId) =>
        Configured && userId == _operatorId && tenantId == _tenantId;

    public async Task<IReadOnlyList<RecoveryJobResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var (requests, results) = GetDirectories();
        var jobs = new List<RecoveryJobResponse>();
        foreach (var file in Directory.EnumerateFiles(requests, "*.json")
            .OrderByDescending(File.GetLastWriteTimeUtc).Take(100))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file), "D", out var id))
                continue;

            try
            {
                if (await ReadJobAsync(requests, results, id, cancellationToken) is { } job)
                    jobs.Add(job);
            }
            catch (InvalidRecoveryJobRecordException error)
            {
                logger.LogWarning("Skipping recovery job {JobId}. {Reason}", id, error.Message);
            }
        }
        return jobs.OrderByDescending(job => job.RequestedAt).ToArray();
    }

    public Task<RecoveryJobResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var (requests, results) = GetDirectories();
        return ReadJobAsync(requests, results, id, cancellationToken);
    }

    private static async Task<RecoveryJobResponse?> ReadJobAsync(
        string requests, string results, Guid id, CancellationToken cancellationToken)
    {
        var request = await ReadAsync(Path.Combine(requests, $"{id:D}.json"), cancellationToken);
        if (request is null || request.Id != id || request.State != "queued")
            return null;

        var result = await ReadAsync(Path.Combine(results, $"{id:D}.json"), cancellationToken);
        if (result is null)
            return request;
        if (result.Id != id || result.Kind != request.Kind || result.GenerationId != request.GenerationId ||
            result.RequestedAt != request.RequestedAt ||
            result.State is not ("running" or "succeeded" or "failed" or "interrupted"))
            throw new InvalidRecoveryJobRecordException("Recovery worker returned an inconsistent job record.");
        return result;
    }

    public async Task<RecoveryJobResponse?> EnqueueAsync(
        QueueRecoveryJobRequest request, CancellationToken cancellationToken)
    {
        var generationId = request.GenerationId ?? request.Id;
        if (await GetAsync(request.Id, cancellationToken) is { } existing)
            return existing.Kind == request.Kind && existing.GenerationId == generationId ? existing : null;

        if (request.Kind == "verify" && await GetAsync(generationId, cancellationToken)
            is not { Kind: "backup", State: "succeeded" })
            return null;

        var (requests, _) = GetDirectories();
        var job = new RecoveryJobResponse(request.Id, request.Kind, generationId, DateTimeOffset.UtcNow, "queued");
        var destination = Path.Combine(requests, $"{job.Id:D}.json");
        var temporary = Path.Combine(requests, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await JsonSerializer.SerializeAsync(stream, job, Json, cancellationToken);
                stream.Flush(flushToDisk: true);
            }
            try
            {
                File.Move(temporary, destination);
                return job;
            }
            catch (IOException) when (File.Exists(destination))
            {
                var current = await GetAsync(job.Id, cancellationToken);
                return current?.Kind == job.Kind && current.GenerationId == job.GenerationId ? current : null;
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private (string Requests, string Results) GetDirectories()
    {
        if (!Configured) throw new IOException("Recovery job queue is disabled.");
        var requests = Path.Combine(_directory!, "requests");
        var results = Path.Combine(_directory!, "results");
        if (!Directory.Exists(requests) || !Directory.Exists(results))
            throw new IOException("Recovery job queue is unavailable.");
        return (requests, results);
    }

    private static Guid ParseId(string? value) => Guid.TryParse(value, out var id) ? id : Guid.Empty;

    private static async Task<RecoveryJobResponse?> ReadAsync(string path, CancellationToken cancellationToken)
    {
        if (new FileInfo(path).LinkTarget is not null)
            throw new InvalidRecoveryJobRecordException("A regular recovery job file is required.");
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is 0 or > RecordLimit)
                throw new InvalidRecoveryJobRecordException("Invalid recovery job file size.");
            return await JsonSerializer.DeserializeAsync<RecoveryJobResponse>(stream, Json, cancellationToken)
                ?? throw new InvalidRecoveryJobRecordException("Invalid recovery job file.");
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (JsonException error)
        {
            throw new InvalidRecoveryJobRecordException("Invalid recovery job file.", error);
        }
    }

    private sealed class InvalidRecoveryJobRecordException(string message, Exception? innerException = null)
        : IOException(message, innerException);
}
