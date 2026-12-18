using System.Collections.Frozen;
using Dapper;
using GenWave.Core.TalkRules;
using Npgsql;

namespace GenWave.MediaLibrary.Station;

/// <summary>
/// Postgres-backed <see cref="ITalkWordChanges"/> over <c>station.talk_word</c> (SPEC F221.10). The store is dumb:
/// it keeps whatever entry it is given within the table's checks; tidying, limits and the shipped list are the
/// caller's.
/// </summary>
/// <remarks>
/// Reads come from one immutable snapshot (<see cref="SnapshotCache{T}"/>). A write clears it only after it has
/// committed, so the next read sees the change with no restart. A failed write throws and leaves the cache alone.
/// </remarks>
sealed class TalkWordChangesRepository(Lazy<NpgsqlDataSource> dataSource) : ITalkWordChanges
{
    readonly SnapshotCache<IReadOnlyDictionary<string, bool>> cache = new(ct => LoadAsync(dataSource, ct));

    public ValueTask<IReadOnlyDictionary<string, bool>> GetAllAsync(CancellationToken ct) => cache.GetAsync(ct);

    public async ValueTask SetAsync(string entry, bool listed, CancellationToken ct)
    {
        await using (var conn = await dataSource.Value.OpenConnectionAsync(ct))
        {
            await conn.ExecuteAsync(new CommandDefinition(
                """
                insert into station.talk_word (entry, listed)
                values (@Entry, @Listed)
                on conflict (entry) do update set listed = excluded.listed, changed_at = now()
                """,
                new { Entry = entry, Listed = listed },
                cancellationToken: ct));
        }

        cache.Clear();
    }

    public async ValueTask ClearAsync(string entry, CancellationToken ct)
    {
        await using (var conn = await dataSource.Value.OpenConnectionAsync(ct))
        {
            await conn.ExecuteAsync(new CommandDefinition(
                "delete from station.talk_word where entry = @Entry",
                new { Entry = entry },
                cancellationToken: ct));
        }

        cache.Clear();
    }

    static async Task<IReadOnlyDictionary<string, bool>> LoadAsync(Lazy<NpgsqlDataSource> dataSource, CancellationToken ct)
    {
        await using var conn = await dataSource.Value.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<(string Entry, bool Listed)>(new CommandDefinition(
            "select entry, listed from station.talk_word", cancellationToken: ct));
        return rows.ToFrozenDictionary(row => row.Entry, row => row.Listed, StringComparer.Ordinal);
    }
}
