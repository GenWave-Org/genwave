namespace GenWave.Host.Catalog;

/// <summary>
/// One entry on the community catalog shelf (SPEC F90.2, generalised to multiple kinds by F103.2),
/// as listed in a validated index.json — metadata and file pointers only. The manifest/meta
/// CONTENT itself is fetched, hash-verified, and cached separately, per slug, by
/// <see cref="CatalogProxyService.GetEntryAsync"/> (SPEC F90.3, F90.4) — never eagerly for the
/// whole shelf just to build this summary.
///
/// <see cref="Kind"/> is the F103.1 discriminator (a persona entry authored before the field
/// existed already resolved to <see cref="CatalogEntryKind.Persona"/> by the time this is
/// constructed — see <see cref="CatalogIndexValidator"/>). <see cref="Manifest"/> is the entry's
/// primary document — a persona's <c>.persona.json</c> card today, a theme's <c>.theme.json</c>
/// once that kind ships — while <see cref="Meta"/> stays the same shape for every kind.
///
/// <see cref="BestFor"/> is empty (never null) when index.json omits the optional field (F90.2's
/// own "tolerate + expose bestFor[] when present" rule) — an absent bag and an empty one are the
/// same "nothing to show" state to every consumer, so callers never need a null check.
///
/// <see cref="Preview"/> (SPEC F103.4, T185) is <see langword="null"/> for every persona entry and
/// for a theme entry whose index predates the field or omits it — genuinely optional, unlike
/// <see cref="BestFor"/>'s "absent means empty" posture, since a swatch set has no meaningful empty
/// value: a caller either has five colours to paint chips with, or it has nothing to show at all.
///
/// <see cref="Assets"/> (SPEC F104.1, F128.1/.2, T193/T292) follows <see cref="BestFor"/>'s "absent
/// means empty" posture, not <see cref="Preview"/>'s "genuinely optional" one: empty (never null) for
/// every theme/show/icon entry — those kinds have no assets concept at all, not merely an omitted
/// one — and non-empty for a <see cref="CatalogEntryKind.Font"/>/<see cref="CatalogEntryKind.Avatar"/>
/// entry, which <see cref="CatalogIndexValidator"/> never constructs with zero (a pack IS its files; a
/// font/avatar entry whose declared assets are missing or malformed is skipped outright rather than
/// admitted with an empty list). A <see cref="CatalogEntryKind.Persona"/> entry is the one exception
/// to "empty means no concept at all": it MAY carry exactly one avatar asset (its own sidecar face,
/// SPEC F128.2) — empty when no face is declared OR when its one declared sidecar is malformed (a
/// round-1 review finding 3 degrade, WARN-logged but the entry still lists), a single element when
/// one validates (<see cref="CatalogIndexValidator.TryValidatePersonaAvatarAsset"/>), never more than
/// one (STORY-331 AC6: two-or-more withholds just this ONE entry, WARN-logged, never the whole index —
/// round-1 review finding 1).
///
/// <see cref="Family"/> (SPEC F104.3, STORY-281 AC1 reconciliation, T194) is the index's OWN
/// optional shelf-card family name — <see langword="null"/> for every persona/theme entry, and for
/// a font entry whose index omits or malforms it (<see cref="Preview"/>'s "genuinely optional"
/// posture, not <see cref="BestFor"/>'s "absent means empty" one: there is no meaningful empty
/// family name). Exists so <c>CatalogController</c>'s zero-fetch shelf listing can show a family
/// without paying for the manifest fetch only the detail route makes — see that DTO's own remarks
/// for why this is a SEPARATE field from the detail route's own manifest-sourced family.
///
/// <see cref="Added"/>/<see cref="Updated"/> (gh-#539) are the index's own optional entry dates,
/// decorative like <see cref="Family"/>: absent or malformed degrades to <see langword="null"/>,
/// never rejects the entry. They drive the shelf's New/Updated badge (<see cref="CatalogFreshness"/>).
///
/// <see cref="Color"/> (gh-#261) is a persona entry's own optional DJ colour token, decorative like
/// <see cref="Family"/>: kept only when <see cref="GenWave.Core.Domain.DjColors.IsWellFormed"/>, otherwise
/// <see langword="null"/>, never rejecting the entry or the index. It may name a token this build's palette
/// does not know (a newer catalog); the shelf DTO falls back to the slug default for that.
/// </summary>
public sealed record CatalogEntrySummary(
    string Slug,
    CatalogEntryKind Kind,
    CatalogAudience Audience,
    IReadOnlyList<string> BestFor,
    CatalogFileRef Manifest,
    CatalogFileRef Meta,
    CatalogThemePreview? Preview,
    IReadOnlyList<CatalogAssetRef> Assets,
    string? Family,
    DateOnly? Added = null,
    DateOnly? Updated = null,
    string? Color = null);
