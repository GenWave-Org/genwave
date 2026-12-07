using System.Collections.Concurrent;
using GenWave.Core.TalkRules;
using Microsoft.Extensions.Logging;

namespace GenWave.Tts;

/// <summary>
/// Reads the opener inputs for one DJ line (SPEC F220.33) on behalf of <see cref="LlmCopyWriter"/>, over <see cref="IOpenerHistory"/>.
/// The usual openers are fixed for a shift, so they are read once per DJ per shift and kept; the recent ones are read every line.
/// With no shift key the usual window moves with the clock, so nothing is kept. A failed read is never kept, and never fails the
/// line: it logs a Warning and answers null.
/// </summary>
/// <param name="history">The history reads.</param>
/// <param name="logger">Where a failed read is logged.</param>
internal sealed class DjLineOpenerReader(IOpenerHistory history, ILogger logger)
{
    // One entry per DJ, holding the latest shift only: shift keys are unique per date, so older ones are never asked for again.
    readonly ConcurrentDictionary<long, (string ShiftKey, UsualOpeners Usual)> usualByPersona = new();

    /// <summary>The opener inputs, or null when the DJ has no lines yet, there is no persona, or the history could not be read.</summary>
    public async Task<TalkOpeners?> ReadAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct)
    {
        if (personaId == 0)
        {
            return null;
        }

        try
        {
            var usual = await UsualAsync(personaId, shiftKey, now, ct);
            var recent = usual is null ? null : await history.ReadRecentAsync(personaId, shiftKey, now, ct);
            if (usual is null || recent is null)
            {
                return null;
            }

            return usual.TooFewLines && usual.Usual.Count == 0 && recent.Count == 0
                ? null
                : new TalkOpeners(usual.Usual, recent, usual.TooFewLines);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Opener history read failed for persona {PersonaId}; this line is written without opener inputs", personaId);
            return null;
        }
    }

    async Task<UsualOpeners?> UsualAsync(long personaId, string? shiftKey, DateTimeOffset now, CancellationToken ct)
    {
        if (shiftKey is not null && usualByPersona.TryGetValue(personaId, out var kept) && kept.ShiftKey == shiftKey)
        {
            return kept.Usual;
        }

        var usual = await history.ReadUsualAsync(personaId, shiftKey, now, ct);
        if (usual is not null && shiftKey is not null)
        {
            usualByPersona[personaId] = (shiftKey, usual);
        }

        return usual;
    }
}
