using System.Globalization;
using Dapper;
using GenWave.Core.TalkRules;
using Npgsql;

namespace GenWave.MediaLibrary.Catalog;

/// <summary>Postgres-backed <see cref="IOriginalYearReader"/> over <c>library.media.original_year</c> (gh-#1172).</summary>
sealed class OriginalYearRepository(NpgsqlDataSource dataSource) : IOriginalYearReader
{
    public async Task<int?> ReadOriginalYearAsync(string mediaId, CancellationToken ct)
    {
        if (!long.TryParse(mediaId, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return null;

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        return await conn.QuerySingleOrDefaultAsync<int?>(new CommandDefinition(
            "select original_year from library.media where id = @id",
            new { id }, cancellationToken: ct));
    }
}
