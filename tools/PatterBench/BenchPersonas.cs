namespace GenWave.PatterBench;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;

/// <summary>
/// The bench's one DJ, standing in for the persona store the rules read on air. The card is the persona's, read by id; there is no
/// persona row (the bench never passes one), so a lookup of the row answers null and the rules fall back to the card, as the writer does.
/// The store's writes are never reached: no rule writes a persona.
/// </summary>
internal sealed class BenchPersonas(long personaId, PersonaCard card) : IPersonaStore, IPersonaCardByIdSource
{
    public Task<PersonaCard?> GetCardAsync(long id, CancellationToken ct) =>
        Task.FromResult<PersonaCard?>(id == personaId ? card : null);

    public Task<Persona?> GetByIdAsync(long id, CancellationToken ct) => Task.FromResult<Persona?>(null);

    public Task<PersonaCard?> GetCardByIdAsync(long id, CancellationToken ct) => GetCardAsync(id, ct);

    public Task<IReadOnlyList<Persona>> GetAllAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Persona>>([]);

    public Task<long?> GetIdBySlugAsync(string slug, CancellationToken ct) => Task.FromResult<long?>(null);

    public Task<PersonaWriteResult> CreateAsync(PersonaDraft draft, CancellationToken ct) => throw ReadOnly();

    public Task<PersonaWriteResult> UpdateAsync(long id, PersonaDraft draft, CancellationToken ct) => throw ReadOnly();

    public Task<PersonaWriteResult> DeleteAsync(long id, CancellationToken ct) => throw ReadOnly();

    private static NotSupportedException ReadOnly() => new("The bench's persona store is read-only.");
}
