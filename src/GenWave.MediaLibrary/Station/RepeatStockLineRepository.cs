using Dapper;
using GenWave.Core.Abstractions;
using GenWave.Core.TalkRules;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GenWave.MediaLibrary.Station;

/// <summary>
/// <see cref="IRepeatStockLineReader"/>: talk that aired a stock line because it repeated itself (gh-#982, gh-#1085).
/// Legacy mode: the <c>repeat-caught</c> booth rows ending in <see cref="BoothLogWriter.RepeatTemplateSuffix"/>. Rules mode
/// writes no such rows, so it also counts <c>station.talk_check</c> rows of mode <c>rules</c> whose outcome was the template
/// and whose repeat rule (<see cref="RepeatRuleIds"/>) was on and flagged for real — one row per line, however many repeat
/// rules flagged it. Same verdict test as <c>v_repeat_catches_7d</c> (db/55): "Could not check" is not a flag.
/// </summary>
sealed class RepeatStockLineRepository(Lazy<NpgsqlDataSource> dataSource, ILogger<RepeatStockLineRepository> logger)
    : IRepeatStockLineReader
{
    /// <summary>The talk rules that judge repeats: the run-of-words check and the catchphrase limit.</summary>
    internal static readonly string[] RepeatRuleIds = ["repeat-phrases", "catchphrase-limits"];

    public async Task<int?> CountSinceAsync(DateTimeOffset since, CancellationToken ct)
    {
        try
        {
            await using var conn = await dataSource.Value.OpenConnectionAsync(ct);
            return await conn.ExecuteScalarAsync<int>(new CommandDefinition(
                """
                select ((select count(*) from station.booth_log
                          where kind = 'repeat-caught' and right(summary, length(@Suffix)) = @Suffix and occurred_at >= @Since)
                      + (select count(*) from station.talk_check c
                          where c.mode = 'rules' and c.outcome = 'template' and c.checked_at >= @Since
                            and exists (select 1 from unnest(@RuleIds) as r(id)
                                         where c.verdicts -> r.id ->> 'on' = 'true'
                                           and jsonb_typeof(c.verdicts -> r.id -> 'flag') = 'object'
                                           and c.verdicts -> r.id -> 'flag' ->> 'reason' <> @CouldNotCheck)))::integer
                """,
                new { Suffix = BoothLogWriter.RepeatTemplateSuffix, Since = since, RuleIds = RepeatRuleIds, CouldNotCheck = TalkRuleReasons.CouldNotCheck },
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
