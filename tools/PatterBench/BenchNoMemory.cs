namespace GenWave.PatterBench;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.TalkRules;
using GenWave.Tts;

/// <summary>
/// The bench has no memories, so the two memory shapers (callbacks, never-mention) have nothing to offer: the gate says memory plays no
/// part in the break, there is no callback to plan and no never-mention list. The rules still run; they answer "nothing to add".
/// </summary>
internal sealed class BenchNoMemory : IMemoryBreakGate, IBreakCallbacks, IMemoryRecallSource
{
    public Task<MemoryBreak?> OpenAsync(TalkSnapshot before, CancellationToken ct) => Task.FromResult<MemoryBreak?>(null);

    public Task<CallbackAsk?> PlanStrictAsync(CallbackBreak callbackBreak, Persona? persona, PersonaCard? card, CancellationToken ct) =>
        Task.FromResult<CallbackAsk?>(null);

    public Task SettleStrictAsync(CallbackAsk ask, long? utteranceId, string? line, bool fallback, CancellationToken ct) => Task.CompletedTask;

    public Task<MemoryPacket> NeverMentionAsync(long personaId, MemoryBudget budget, CancellationToken ct) =>
        Task.FromResult(MemoryPacket.Empty);
}
