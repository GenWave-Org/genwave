using Dapper;
using GenWave.Core.Abstractions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GenWave.MediaLibrary.Station;

/// <summary>
/// <see cref="IRepeatStockLineReader"/> over the <c>repeat-caught</c> booth rows whose outcome was
/// the template (gh-#982). Matches the summary suffix <see cref="BoothLogWriter"/> writes, the
/// same way <c>v_repeat_catches_7d</c> (db/51) matches "— trimmed".
/// </summary>
sealed class RepeatStockLineRepository(Lazy<NpgsqlDataSource> dataSource, ILogger<RepeatStockLineRepository> logger)
    : IRepeatStockLineReader
{
    public async Task<int?> CountSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        try
        {
            await using var conn = await dataSource.Value.OpenConnectionAsync(ct);
            return await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                "select count(*)::integer from station.booth_log " +
                "where kind = 'repeat-caught' and right(summary, length(@Suffix)) = @Suffix and occurred_at >= @Since",
                new { Suffix = BoothLogWriter.RepeatTemplateSuffix, Since = since },
                cancellationToken: ct));
        }
        // ArgumentException: no station connection string is configured, so the lazy data source cannot be built.
        catch (Exception ex) when (ex is NpgsqlException or ArgumentException)
        {
            logger.LogWarning(ex, "Repeat stock-line count unavailable: the station database could not be reached");
            return null;
        }
    }
}
