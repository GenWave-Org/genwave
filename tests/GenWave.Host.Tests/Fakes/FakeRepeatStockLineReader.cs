using GenWave.Core.Abstractions;

namespace GenWave.Host.Tests.Fakes;

/// <summary>An in-memory <see cref="IRepeatStockLineReader"/> holding the <c>occurred_at</c> of each repeat-to-template row; counts like the SQL does (at or after <c>since</c>).</summary>
public sealed class FakeRepeatStockLineReader(params DateTimeOffset[] occurredAt) : IRepeatStockLineReader
{
    public Task<int?> CountSinceAsync(DateTimeOffset since, CancellationToken ct) =>
        Task.FromResult<int?>(occurredAt.Count(at => at >= since));
}
