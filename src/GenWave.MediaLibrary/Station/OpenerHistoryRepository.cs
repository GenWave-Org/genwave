using Dapper;
using GenWave.Core.TalkRules;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GenWave.MediaLibrary.Station;

/// <summary>
/// Postgres-backed <see cref="IOpenerHistory"/> over <c>station.utterance</c> (SPEC F220.33). Only the DJ's own accepted
/// <c>patter</c> rows count, and template fallbacks never do. Openers are worked out in C# by <see cref="TalkOpener"/>.
/// </summary>
sealed class OpenerHistoryRepository(Lazy<NpgsqlDataSource> dataSource, ILogger<OpenerHistoryRepository> logger)
    : IOpenerHistory
{
    const int MinimumLines = 20;
    const int UsualDivisor = 20; // 5%: an opener is usual when count * 20 >= lines.
    const int RecentLines = 4;
    static readonly TimeSpan UsualWindow = TimeSpan.FromDays(7);
    static readonly TimeSpan NoShiftWindow = TimeSpan.FromMinutes(60);

    public Task<UsualOpeners?> ReadUsualAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct) =>
        ReadAsync(async conn =>
        {
            // Npgsql refuses a timestamptz parameter with a non-zero offset (the station clock carries its time zone's offset).
            now = now.ToUniversalTime();
            var shiftStart = shiftKey is null
                ? now - NoShiftWindow
                : await ShiftStartAsync(conn, personaId, shiftKey, now, ct);
            return UsualOf(await UsualTextsAsync(conn, personaId, shiftStart, ct));
        }, ct);

    public Task<TalkList<string>?> ReadRecentAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct) =>
        ReadAsync(async conn =>
            RecentOf(await RecentTextsAsync(conn, personaId, shiftKey, now.ToUniversalTime() - NoShiftWindow, ct)), ct);

    async Task<T?> ReadAsync<T>(Func<NpgsqlConnection, Task<T>> read, CancellationToken ct)
        where T : class
    {
        try
        {
            await using var conn = await dataSource.Value.OpenConnectionAsync(ct);
            return await read(conn);
        }
        // ArgumentException: no station connection string is configured, so the lazy data source cannot be built.
        catch (Exception ex) when (ex is NpgsqlException or ArgumentException)
        {
            logger.LogWarning(ex, "Opener history unavailable: the station database could not be reached");
            return null;
        }
    }

    static TalkList<string> RecentOf(IReadOnlyList<string> recentTexts) =>
        new(recentTexts.Select(TalkOpener.Of).OfType<string>());

    static UsualOpeners UsualOf(IReadOnlyList<string> usualTexts)
    {
        if (usualTexts.Count < MinimumLines)
        {
            return new UsualOpeners(TalkList<string>.Empty, true);
        }

        var usual = usualTexts
            .Select(TalkOpener.Of)
            .OfType<string>()
            .GroupBy(opener => opener, StringComparer.Ordinal)
            .Where(group => group.Count() * UsualDivisor >= usualTexts.Count)
            .Select(group => group.Key)
            .Order(StringComparer.Ordinal);
        return new UsualOpeners(new TalkList<string>(usual), false);
    }

    static async Task<DateTimeOffset> ShiftStartAsync(
        NpgsqlConnection conn, long personaId, string shiftKey, DateTimeOffset now, CancellationToken ct)
    {
        // Dapper hands a timestamptz scalar back as a UTC DateTime, not a DateTimeOffset.
        var start = await conn.ExecuteScalarAsync<DateTime?>(new CommandDefinition(
            """
            select min(written_at)
            from station.utterance
            where persona_id = @personaId and kind = 'patter' and shift_key = @shiftKey
            """,
            new { personaId, shiftKey }, cancellationToken: ct));
        return start is { } utc ? new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)) : now;
    }

    static async Task<IReadOnlyList<string>> UsualTextsAsync(
        NpgsqlConnection conn, long personaId, DateTimeOffset shiftStart, CancellationToken ct) =>
        (await conn.QueryAsync<string>(new CommandDefinition(
            """
            select text
            from station.utterance
            where persona_id = @personaId and kind = 'patter' and not fallback
              and written_at >= @windowStart and written_at < @shiftStart
            """,
            new { personaId, windowStart = shiftStart - UsualWindow, shiftStart }, cancellationToken: ct))).AsList();

    static async Task<IReadOnlyList<string>> RecentTextsAsync(
        NpgsqlConnection conn, long personaId, string? shiftKey, DateTimeOffset noShiftSince, CancellationToken ct) =>
        (await conn.QueryAsync<string>(new CommandDefinition(
            """
            select text
            from station.utterance
            where persona_id = @personaId and kind = 'patter' and not fallback
              and (case when @shiftKey::text is null then written_at >= @noShiftSince else shift_key = @shiftKey::text end)
            order by written_at desc, id desc
            limit @recentLines
            """,
            new { personaId, shiftKey, noShiftSince, recentLines = RecentLines }, cancellationToken: ct))).AsList();
}
