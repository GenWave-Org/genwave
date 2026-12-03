namespace GenWave.Core.Domain;

/// <summary>
/// The one owner of the DJ colour palette (gh-#261). A DJ's colour is a token name, never a hex: the UI maps a
/// token to a literal class, so contrast is proven once. Holds the ten tokens, the shape check, the stable
/// per-slug default, and the roster-aware resolver that keeps up to ten DJs distinct.
/// </summary>
public static class DjColors
{
    /// <summary>The palette, in slot order. Pinned by the catalog schema enum and the admin-ui class map.</summary>
    public static IReadOnlyList<string> Tokens { get; } =
        ["red", "orange", "yellow", "green", "teal", "blue", "indigo", "purple", "pink", "brown"];

    /// <summary>Longest token a card may carry, so a catalog from a newer palette still imports.</summary>
    const int MaxTokenLength = 24;

    /// <summary>True when <paramref name="token"/> is one of the ten palette tokens (case-sensitive).</summary>
    public static bool IsKnown(string? token) => token is not null && Tokens.Contains(token, StringComparer.Ordinal);

    /// <summary>True when <paramref name="token"/> matches <c>^[a-z][a-z0-9-]{0,23}$</c> (known or not).</summary>
    public static bool IsWellFormed(string? token)
    {
        if (token is null || token.Length is 0 or > MaxTokenLength)
            return false;
        if (token[0] is < 'a' or > 'z')
            return false;
        return token.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '-');
    }

    /// <summary>The slug's own palette slot: FNV-1a (not <c>string.GetHashCode</c>, which is randomised per process).</summary>
    public static string DefaultFor(string? slug) => Tokens[(int)(Fnv1a(slug ?? string.Empty) % (uint)Tokens.Count)];

    /// <summary>
    /// The colour each DJ shows, keyed by id. Walks DJs in id order: a DJ with a known explicit token keeps it and
    /// claims it first; every other DJ (unset, or an unknown token) takes its slug's hash slot and probes to the next
    /// free one. Distinct for up to ten DJs; past ten the palette repeats.
    /// </summary>
    public static IReadOnlyDictionary<long, string> Resolve(IEnumerable<(long Id, string Slug, string? Color)> roster)
    {
        var ordered = roster.OrderBy(dj => dj.Id).ToArray();
        var resolved = new Dictionary<long, string>();
        var taken = new HashSet<string>(StringComparer.Ordinal);

        foreach (var dj in ordered.Where(dj => IsKnown(dj.Color) && !taken.Contains(dj.Color!)))
        {
            resolved[dj.Id] = dj.Color!;
            taken.Add(dj.Color!);
        }

        foreach (var dj in ordered.Where(dj => !resolved.ContainsKey(dj.Id)))
        {
            // An explicit colour another DJ already holds is honoured as-is: the operator chose it.
            if (IsKnown(dj.Color))
            {
                resolved[dj.Id] = dj.Color!;
                continue;
            }

            resolved[dj.Id] = NextFree(dj.Slug, taken);
        }

        return resolved;
    }

    static string NextFree(string? slug, HashSet<string> taken)
    {
        var start = (int)(Fnv1a(slug ?? string.Empty) % (uint)Tokens.Count);
        for (var step = 0; step < Tokens.Count; step++)
        {
            var candidate = Tokens[(start + step) % Tokens.Count];
            if (taken.Add(candidate))
                return candidate;
        }

        // Palette exhausted (more than ten DJs): repeat the slug's own slot.
        return Tokens[start];
    }

    static uint Fnv1a(string text)
    {
        var hash = 2166136261u;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(text))
            hash = unchecked((hash ^ b) * 16777619u);
        return hash;
    }
}
