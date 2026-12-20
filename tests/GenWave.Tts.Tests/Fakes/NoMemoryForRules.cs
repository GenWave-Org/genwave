namespace GenWave.Tts.Tests.Fakes;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;

/// <summary>Memory seams that offer nothing, so the two memory shapers (callbacks, never-mention) add no note to a break.</summary>
public sealed class NoMemoryForRules : IBreakCallbacks, IMemoryRecallSource
{
    public Task<CallbackAsk?> PlanStrictAsync(CallbackBreak callbackBreak, Persona? persona, PersonaCard? card, CancellationToken ct) =>
        Task.FromResult<CallbackAsk?>(null);

    public Task SettleStrictAsync(CallbackAsk ask, long? utteranceId, string? line, bool fallback, CancellationToken ct) => Task.CompletedTask;

    public Task<MemoryPacket> NeverMentionAsync(long personaId, MemoryBudget budget, CancellationToken ct) =>
        Task.FromResult(MemoryPacket.Empty);
}
