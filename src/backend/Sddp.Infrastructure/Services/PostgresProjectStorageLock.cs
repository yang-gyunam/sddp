using Microsoft.EntityFrameworkCore;
using Npgsql;
using Sddp.Abstractions.Exceptions;
using Sddp.Abstractions.Interfaces;
using Sddp.Abstractions.ValueObjects;
using Sddp.Infrastructure.Persistence.Contexts;

namespace Sddp.Infrastructure.Services;

public sealed class PostgresProjectStorageLock(SddpDbContext db) : IProjectStorageLock
{
    public async Task<IAsyncDisposable?> AcquireAsync(GlobalUniqueId projectId, string resource, CancellationToken cancellationToken)
    {
        // In-memory fixtures have no shared database or remote workers.
        if (!db.Database.IsNpgsql()) return null;
        try
        {
            return await AcquireDatabaseLockAsync($"sddp:volume:{resource}:{projectId}", cancellationToken);
        }
        catch (NpgsqlException ex) when (ex.IsTransient || ex.SqlState is PostgresErrorCodes.QueryCanceled or PostgresErrorCodes.LockNotAvailable)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new ProjectStorageUnavailableException(ex);
        }
    }

    private async Task<IAsyncDisposable?> AcquireDatabaseLockAsync(string key, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
            return null; // The caller's transaction owns the lock through commit.
        }

        // Descriptor publication spans the command's commit. Keep the lease independent
        // of EF retries and of the application's normal connection pool.
        var settings = new NpgsqlConnectionStringBuilder(db.Database.GetConnectionString())
        {
            ApplicationName = "SDDP project storage locks",
            Enlist = false
        };
        var connection = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using var command = new NpgsqlCommand(
                "SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, transaction);
            command.Parameters.AddWithValue("key", key);
            await command.ExecuteNonQueryAsync(cancellationToken);
            return new Lease(connection, transaction);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class Lease(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try { await transaction.DisposeAsync(); }
            finally { await connection.DisposeAsync(); }
        }
    }
}
