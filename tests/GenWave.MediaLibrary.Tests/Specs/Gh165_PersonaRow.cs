// gh-#165 — Persona rows load by column name, not constructor arity
//
// Dapper used to hydrate Persona through its positional constructor, so every query had to list every
// column and a missed one threw at runtime. PersonaRow fills settable properties by name instead. These
// facts keep it in step with Persona: a new Persona field without a PersonaRow property fails here.

using System.Reflection;
using GenWave.Core.Domain;
using GenWave.MediaLibrary.Station;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeaturePersonaRow
{
    public sealed class ScenarioTheRowCoversEveryPersonaField
    {
        static readonly ParameterInfo[] PersonaFields = typeof(Persona)
            .GetConstructors()
            .OrderByDescending(c => c.GetParameters().Length)
            .First(c => c.GetParameters().All(p => p.ParameterType != typeof(Persona)))
            .GetParameters();

        static readonly Dictionary<string, PropertyInfo> RowProperties = typeof(PersonaRow)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .ToDictionary(p => p.Name, StringComparer.Ordinal);

        [Fact]
        public void EveryPersonaFieldHasASettableRowProperty() =>
            Assert.All(PersonaFields, field =>
            {
                Assert.True(RowProperties.TryGetValue(field.Name!, out var prop), $"PersonaRow has no {field.Name}");
                Assert.Equal(field.ParameterType, prop.PropertyType);
                Assert.NotNull(prop.SetMethod);
            });

        [Fact]
        public void TheRowHasAParameterlessConstructor() =>
            Assert.NotNull(typeof(PersonaRow).GetConstructor(Type.EmptyTypes));
    }

    public sealed class ScenarioToPersonaCarriesEveryValue
    {
        static readonly DateTime Created = new(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        static readonly DateTime Updated = new(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        static readonly DateTime Imported = new(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc);

        readonly Persona persona = new PersonaRow
        {
            Id = 42,
            Name = "Captain Flip",
            Backstory = "Countdowns.",
            Style = "Loud.",
            Voice = "am_adam",
            CreatedAt = Created,
            UpdatedAt = Updated,
            ImportedFrom = "captain-flip",
            ImportedAt = Imported,
            Slug = "captain-flip",
        }.ToPersona();

        [Fact]
        public void EveryValueArrives() =>
            Assert.Equal(
                new Persona(42, "Captain Flip", "Countdowns.", "Loud.", "am_adam", Created, Updated,
                    "captain-flip", Imported, "captain-flip"),
                persona);
    }

    public sealed class ScenarioAnUnselectedColumnKeepsItsDefault
    {
        // The card migrator selects only five columns; the rest must default, not throw.
        readonly Persona persona = new PersonaRow { Id = 7, Name = "Default" }.ToPersona();

        [Fact]
        public void TheSlugIsEmpty() => Assert.Equal("", persona.Slug);

        [Fact]
        public void TheImportStampIsNull() => Assert.Null(persona.ImportedFrom);
    }
}
