namespace GenWave.Host.Api;

/// <summary>The optional persona fields a sparse PATCH may explicitly clear (gh-#261, gh-#670).</summary>
[Flags]
public enum PersonaClears
{
    None = 0,
    Color = 1,
}
