namespace GenWave.Tts;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using Microsoft.Extensions.Logging;

/// <summary>
/// The memory half of <see cref="CrosstalkScriptWriter"/> (SPEC F218.14, STORY-535): reads each speaker's
/// own recent utterances (the rules judge repeats against THEIR history, never the other speaker's), and
/// stores the lines that air. A side without a persona id, or a writer without a store, does
/// nothing here.
/// </summary>
internal sealed class CrosstalkLineMemory(
    IUtteranceStore? utteranceStore, ILogger logger)
{
    /// <summary>How many of the speaker's newest utterances are read (SPEC F218.11).</summary>
    internal const int Window = 10;

    /// <summary>The <c>segment_kind</c> every stored crosstalk line carries.</summary>
    public const string SegmentKind = "CrosstalkLine";

    /// <summary>One speaker's own non-template recent texts, newest first, and the rows as read (fallbacks included) for the rules' snapshot.</summary>
    public sealed record SpeakerHistory(
        CrosstalkSpeaker Speaker, long PersonaId, string PersonaName, IReadOnlyList<string> Texts, IReadOnlyList<UtteranceEntry> Rows);

    public async Task<IReadOnlyList<SpeakerHistory>> ReadHistoriesAsync(CrosstalkExchangeRequest request, CancellationToken ct)
    {
        if (utteranceStore is null)
            return [];

        var histories = new List<SpeakerHistory>(2);
        if (request.HostPersonaId is { } hostId)
            histories.Add(await ReadAsync(CrosstalkSpeaker.Host, hostId, request.HostCard.Name, utteranceStore, ct));
        if (request.NeighborPersonaId is { } neighborId)
            histories.Add(await ReadAsync(CrosstalkSpeaker.Neighbor, neighborId, request.NeighborCard.Name, utteranceStore, ct));
        return histories;
    }

    /// <summary>Records every aired line under its speaker (SPEC F218.14, STORY-535 AC2). A fault costs the record, never the exchange.</summary>
    public async Task StoreAsync(CrosstalkExchangeRequest request, CrosstalkAiredScript script, CancellationToken ct)
    {
        if (utteranceStore is null)
            return;

        foreach (var line in script.Lines)
        {
            var personaId = line.Speaker == CrosstalkSpeaker.Host ? request.HostPersonaId : request.NeighborPersonaId;
            if (personaId is not { } id)
                continue;

            // Crosstalk is stocked ahead and spends no capped quirks (T688), so its shift key only dates the line.
            var shiftKey = ShiftKey.Unscheduled(id, DateOnly.FromDateTime(request.StationLocalNow.DateTime));
            try
            {
                await utteranceStore.RecordAsync(
                    new NewUtterance(id, request.ShowId, UtteranceKind.Crosstalk, SegmentKind, shiftKey, SoundTags.Strip(line.Text), Fallback: false),
                    ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Storing a crosstalk line for persona {PersonaId} failed; the exchange still airs", id);
            }
        }
    }

    async Task<SpeakerHistory> ReadAsync(
        CrosstalkSpeaker speaker, long personaId, string personaName, IUtteranceStore store, CancellationToken ct)
    {
        try
        {
            var recent = await store.RecentAsync(personaId, Window, ct);
            return new SpeakerHistory(speaker, personaId, personaName, recent.Where(e => !e.Fallback).Select(e => e.Text).ToList(), recent);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Recent-lines read failed for crosstalk persona {PersonaId}; its lines go unchecked", personaId);
            return new SpeakerHistory(speaker, personaId, personaName, [], []);
        }
    }
}
