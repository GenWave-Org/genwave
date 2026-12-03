using GenWave.Core.Domain;

namespace GenWave.MediaLibrary.Station;

/// <summary>
/// Dapper's flat projection of a <c>station.persona</c> row (gh-#165). Settable properties, not a
/// positional record: Dapper fills them by name, so a query may select any subset of columns and a
/// new column on <see cref="Persona"/> can't break a query that doesn't select it. Hydrating
/// <see cref="Persona"/> directly matched its constructor by exact arity, so every query had to list
/// every column, and a missed one threw at runtime (once silently, inside boot migration).
/// </summary>
sealed class PersonaRow
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Backstory { get; set; } = "";
    public string Style { get; set; } = "";
    public string Voice { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public string? ImportedFrom { get; set; }
    public DateTime? ImportedAt { get; set; }
    public string Slug { get; set; } = "";

    public Persona ToPersona() =>
        new(Id, Name, Backstory, Style, Voice, CreatedAt, UpdatedAt, ImportedFrom, ImportedAt, Slug);
}
