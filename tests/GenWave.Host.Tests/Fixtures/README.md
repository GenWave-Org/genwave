# Fixtures

## `golden.persona.json` — cross-repo parity pin (PLAN T107, STORY-231 AC2)

Byte-for-byte identical to `genwave-catalog`'s own `fixtures/golden.persona.json`, pinned at
`genwave-catalog@6c7faff56e3292a77cbb1b563fa87d7056f41140`. Both repos ship the SAME artifact so a
drift in either the app's `PersonaCardSerializer` or the catalog's card schema shows up as exactly
one deterministic red test — no cross-repo network call involved.

`Specs/Story231_GoldenCardParity.cs` proves this file imports, unmodified, through the real F79
import endpoint (`POST /api/personas/{slug}/import`) and round-trips byte-exactly through
`PersonaCardSerializer` — a hand-edit that breaks either property goes red here.

**Regenerate ONLY by copying `fixtures/golden.persona.json` from `genwave-catalog` verbatim** — run
from the parent directory holding both repo checkouts as siblings (`genwave/` and
`genwave-catalog/`), both path halves repo-root-relative:

```
cp genwave-catalog/fixtures/golden.persona.json genwave/tests/GenWave.Host.Tests/Fixtures/golden.persona.json
```

and update the pinned commit above. Never hand-edit this file in place — see
`genwave-catalog/README.md`'s own "golden fixture" section for how that repo generates it from
this app's real serializer in the first place.

## `golden.theme.json` — the `.theme.json` format contract (PLAN T177, STORY-269 AC5)

The opposite direction from `golden.persona.json` above: authored HERE first (a real, complete
`ThemeManifest` — distinct slug `golden-frequency`, never a shipped theme's own slug), staged for
`genwave-catalog` to commit byte-for-byte identical in a later task (T178+) — the same
cross-repo parity pin, just flowing app → catalog instead of catalog → app, because the format
didn't have a catalog-side owner yet when this fixture was authored.

`Specs/Story269_CatalogKindSeam.cs`'s `ScenarioTheGoldenThemeFixtureRoundTrips` proves this file
parses through the real `ThemeCatalog.Load` path and round-trips byte-exactly through
`ThemeManifestSerializer` — a hand-edit that breaks either the parser or the serializer's naming
policy goes red here.

**Regenerate ONLY by hand-authoring a new complete, valid manifest** (there is no catalog-side
copy to pull from yet) and re-running the round-trip fact until it's green — never partially edit
an existing field, since the fixture's whole job is being one fully-authored, byte-stable document.

## `mixed-catalog-index.json` — the shelf's kind-routed fake index (PLAN T185, STORY-273)

A fake `index.json`, shaped exactly per `genwave-catalog`'s `schemas/index.schema.json` and
`tools/build_index.py`'s own emitted shape: one persona entry (`bestFor`, the legacy `card` file-ref,
no `kind` key — the pre-F103.2 shape T176 must keep parsing) and one `kind:"theme"` entry (the
`manifest` file ref, plus the optional `preview` object T185 admits). The theme entry's `slug` and
`preview` swatch values are `golden-frequency`'s own light/dark `bg`/`surface`/`ink`/`accent`/
`accent-2` tokens (see `golden.theme.json` above) — realistic values, not placeholders, while the
`manifest`/`meta` `sha256` fields stay placeholder-shaped (64 hex chars): the index ROUTE this
fixture drives (`GET /api/catalog/index`) never fetches an entry's manifest/meta bytes to build the
shelf listing, so nothing here needs to hash-verify against real file content.

`Specs/Story273_ThemeShelfPreview.cs` drives this file through the real `GET /api/catalog/index`
route and separately through `CatalogIndexValidator.TryValidate` directly, proving the shelf lists
both kinds and the theme entry's preview swatches reach the wire — never regenerate this file to
add a THIRD entry/kind without updating that spec's own entry-count assertions.

## `golden.font.json` — the `.font.json` FORMAT contract, not a byte-parity promise (PLAN T193, STORY-279 AC3)

The same authored-here-first pattern as `golden.theme.json` above, applied to the font kind (SPEC
F104.1/F104.2): a real, complete `CatalogFontManifest` for **Space Grotesk** (OFL-1.1, one upright
face) — family/files/licence/provenance fields shaped per `FONTS.md`'s own provenance-record
convention. Unlike `golden.theme.json`, this is deliberately NOT staged for `genwave-catalog` to
commit byte-for-byte identical: it pins the SHAPE `CatalogFontManifestSerializer` round-trips (field
names, nesting, the `null`-vs-string `version` posture), not the actual Space Grotesk pack's real
content — `"subset": "text"` (note-level review finding) is honest about what `golden-font.woff2`
below actually is (a `--text="GenWave 0123456789"` cut, not a real latin subset), and `"version":
"2.000"` is the real upstream TTF's own name ID 5 (`fonttools` `ttx`/`fonttools varLib.instancer`
convention, the JBM/Grenze vendoring precedent this app's own `FONTS.md` already follows for its
bundled fonts). T197's real Space Grotesk catalog pack will be a TRUE latin subset with its own,
different hash and `"subset": "latin"` — this fixture never claims to be that pack early.

`Specs/Story279_FontKindAssets.cs`'s `ScenarioGoldenParityFixtures.GoldenFontJsonRoundTripsByteStable`
proves this file round-trips byte-exactly through `CatalogFontManifestSerializer` — a hand-edit
that breaks either the shape or the serializer's naming policy goes red here.

**Regenerate ONLY by hand-authoring a new complete, valid manifest** and re-running the round-trip
fact until it's green — never partially edit an existing field.

## `golden-font.woff2` — the first BINARY golden fixture (PLAN T193, STORY-279 AC3)

A real, tiny woff2 face — Space Grotesk's own upstream variable TTF
(`github.com/floriankarsten/space-grotesk`), **text-subsetted** to `--text="GenWave 0123456789"`
(17 codepoints — deliberately NOT a latin subset) with `fonttools`' `pyftsubset` so the committed
fixture stays small (7,844 bytes). The T177 parity precedent applied to binary content for the
first time: this app has no runtime consumer for the bytes yet (that is T194's fetch/verify
transport), so the fixture's whole job today is being a real, valid woff2 with a known sha256 —
`4f8000489733987cfe711fb469bd932a3024290bea8bc44151f6807f588932ee` — for transport/parity specs in
BOTH repos. It is a FORMAT/transport fixture only: T197's real Space Grotesk pack will be a true
latin subset with its own, different bytes and hash (see the `golden.font.json` section above).

`Specs/Story279_FontKindAssets.cs`'s `ScenarioGoldenParityFixtures.TheGoldenWoff2FixtureHashesToItsRecordedSha256`
pins that hash directly; `Fixtures/font-catalog-index.json` below reuses the SAME real hash+byte
count in its `assets[]` entry, so a hand-edit that silently swaps this file's bytes goes red in two
places, not one.

**Regenerate ONLY via the recipe above** (a fresh `pyftsubset` invocation against the same upstream
TTF and text set) and update every hash this file's own remarks above name.

## `golden.show.json` — cross-repo parity pin (PLAN T254, STORY-315, the T107 precedent)

Byte-for-byte identical to `genwave-catalog`'s own `fixtures/golden.show.json`, pinned at
`genwave-catalog@8be3d002e66d674bbd97adb01dc3d4d5db6ffdf8`. The SAME catalog→app direction as
`golden.persona.json` above (not `golden.theme.json`'s app→catalog one — a show-manifest document
has no catalog-side owner gap to fill; genwave-catalog authored this fixture first, T253): both repos
ship the SAME artifact so a drift in either the app's `ShowManifestParser` or the catalog's
`show-manifest.schema.json` shows up as exactly one deterministic red test, no cross-repo network
call involved.

`Specs/Story315_ShowImport.cs`'s `GoldenParityPinsTheCrossRepoContract` proves this file imports,
unmodified, through the real F79 shell (`POST /api/shows/{slug}/import`) — there is no
`ShowManifestSerializer` to round-trip through (unlike `golden.theme.json`'s reserialize proof):
`Show` is a flat `station.show` row, not a JSON blob, so the shell's own parse-then-persist path IS
the round trip.

**Regenerate ONLY by copying `fixtures/golden.show.json` from `genwave-catalog` verbatim** — run from
the parent directory holding both repo checkouts as siblings (`genwave/` and `genwave-catalog/`),
both path halves repo-root-relative:

```
cp genwave-catalog/fixtures/golden.show.json genwave/tests/GenWave.Host.Tests/Fixtures/golden.show.json
```

and update the pinned commit above. Never hand-edit this file in place — see
`genwave-catalog/README.md`'s own "golden fixture" section for how that repo generates/curates it.

## `gh520-real-art-512.png` / `gh520-real-art-large.png` — the gh-#520 hotfix's real-art-class fixtures

Two REAL, first-party PNGs — not synthetic ffmpeg `testsrc` patterns — needed because gh-#520's own
bug (`ImageNormalizeService`'s ffmpeg re-encode measurably losing to the ImageMagick max-compression
that produced the catalog's own avatar seeds) only reproduces against genuinely high-information-
content art; a synthetic flat/gradient pattern compresses far too well to ever exercise the ceiling
either version of the code enforces. `TestImages.CreatePng`/`CreateHighBitDepthPng` (ffmpeg-generated)
cannot stand in: a pure noise fill is EITHER trivially compressible (low-entropy patterns) or
incompressible in a way real photographic/illustrated art never is (uniform random noise, the
existing `CreateHighBitDepthPng` fixture's own job) — neither shape matches "real art near a real
compression ceiling." ImageMagick (`convert`) can regenerate a fixture LIKE this locally, but `ci.yml`
installs ffmpeg only, so the generation recipe itself is not CI-reproducible; committing the actual
repro assets is the SAFEST option named at gh-#520's own build time, not a shortcut.

Both files are first-party GenWave-authored CC0 1.0 Universal art (`genwave-catalog`'s own
`LICENSE`/README: catalog content is CC0 unless otherwise noted, and both source files below are
GenWave's own, `avatar-pack-two.meta.json`'s `"author": "GenWave"`) — safe to vendor here with
provenance noted, same footing as this codebase's other binary fixtures above.

- **`gh520-real-art-512.png`** — copied verbatim from `genwave-catalog/entries/avatars/avatar-pack-two/maxxie-volt.png`
  (511,707 bytes, exactly 512×512, ImageMagick-max-compressed at catalog-CI publish time, no
  ancillary chunks). The literal gh-#520 bug-report asset for the INSTALL path: measured
  511,707 → 662,829 bytes under the pre-fix ffmpeg re-encode (busting the old 512 KiB ceiling),
  511,707 → 511,707 (byte-identical) under the fast-path `PngMetadataStripper` fix, since it already
  carries no metadata to strip.
- **`gh520-real-art-large.png`** — copied verbatim from `avatars/transparent/nova-demo-1.png` in the
  sibling `avatars/` working tree (1,948,878 bytes, 1024×1024, carries real ancillary chunks —
  `cHRM`/`bKGD`/`tIME`/`tEXt`×2 — so it also still exercises metadata stripping via the ffmpeg
  fallback, since 1024×1024 is not the fast path's exact-512×512 shape). The literal gh-#520
  bug-report asset for the UPLOAD path: measured re-encode to 629,193 bytes at the OLD ffmpeg
  settings/512 KiB ceiling (a refusal), 541,265 bytes at the gh-#520 max-compression settings/768 KiB
  ceiling (a success).

`Specs/Story332_AvatarPacksIntoTheLibrary.cs`/`Specs/Story333_TheWornFace.cs` drive these through the
real production install/upload routes. **Never regenerate** — these are the ACTUAL bug-report assets;
a "fresh" regeneration would no longer be the artifact gh-#520 was measured against.

## `font-catalog-index.json` — a font entry with real asset hashes (PLAN T193, STORY-279 AC4)

A sibling to `mixed-catalog-index.json` (never that file itself — see its own remarks on why a third
entry/kind never lands there without updating Story273's entry-count assertions): one persona entry
(`valid-dj`, placeholder-shaped hashes, exactly `mixed-catalog-index.json`'s own persona entry) and
one `kind:"font"` entry (`space-grotesk`) whose manifest/meta stay placeholder-shaped (this fixture's
own route never fetches manifest/meta content either) but whose single `assets[]` entry carries
`golden-font.woff2`'s REAL sha256 and byte count.

`Specs/Story279_FontKindAssets.cs`'s `ScenarioOlderAppsSkipFontEntries.AnIndexCarryingAFontEntryStillServesEveryOtherEntry`
drives this file through `CatalogIndexValidator.TryValidate` directly, proving a `kind:"font"` entry
is now admitted (not forward-compat-skipped) alongside every other entry on the shelf.

## `abstractions-5.10.0-surface.txt` — the Abstractions package surface pin (PLAN T453/T530, STORY-431 AC6)

Generated by `Support/PublicSurface.cs`'s `PublicSurface.Of`: one provenance header line, then every
exported type and public/protected member as one line each, `LC_ALL=C sort`-ordered with no
duplicates and no assembly identity (`Version=`, `PublicKeyToken`).

Two provenances are permitted for the dll `PublicSurface.Of` runs against, and the header line
states which one applies:

- the **PUBLISHED** `genwave.abstractions.<version>.nupkg`'s `lib/net10.0/GenWave.Abstractions.dll`,
  when a package already exists for the version this fixture is named after; or
- the **release commit's own Release build** of `src/GenWave.Abstractions`, for the version being
  cut in the same PR that bumps the fixture — because the package only publishes once Dean tags that
  version (a later PLAN item), so no nupkg exists yet at bump time.

Never a branch build otherwise, and never a hand-edit either way.

`Specs/Story431_SponsorSettingsAndRelease.cs`'s `ScenarioAbstractionsUnchanged.ThePackageSurfaceDiffVs5100IsEmpty`
diffs the surface of the build under test against this file and requires an empty diff, so the package
surface stays byte-identical between regenerations. (SPEC F176.4 is where that check started — it
ruled v5.8.0 ship with "**Abstractions unchanged** … verified by package diff at the release cut";
this fixture generalises it to every release since.) **Regenerate ONLY with `tools/SurfaceGen`**
(gh-#822) when a legitimate Abstractions bump ships. It compiles this same `Support/PublicSurface.cs`
against `src/GenWave.Abstractions` and writes `abstractions-<version>-surface.txt` with the right
header:

```
# the release commit's own Release build (refuses a Debug build)
dotnet run --project tools/SurfaceGen -c Release -- <version>

# the published package's dll
dotnet run --project tools/SurfaceGen -c Release -- <version> --nupkg-dll <path>/lib/net10.0/GenWave.Abstractions.dll
```

Point both csproj `<None>` links (Host.Tests and Architecture.Tests) and both specs at the new file
name in the same PR. Never hand-edit this file to tolerate a diff.

⚠️ **And always diff the regenerated file against the previous baseline before committing it.** Under
the second provenance the fixture is derived from the same build the fact reads, so the fact cannot
fail at the commit that regenerates it — "never hand-edit" has no teeth there, because nobody needs
to hand-edit, they need only regenerate. So account for every line of that diff by hand: additions
must be exactly the contract change the PR intends, and **removals must be zero**. A removal is a
breaking change and needs a major bump, not a new baseline. Put the two counts in the PR body.
`SurfaceGen` prints both counts and every changed line against the newest other baseline, and exits
1 on any removal.

### ⏳ Pending-publication amendment (PLAN T683, F218.5)

`QuirkRule` and `PersonaCard.QuirkRules` (SPEC F218.5, gh-#293 gh-#920) landed in
`src/GenWave.Abstractions` BEFORE the package that carries them is published. This fixture stays
byte-identical to the published 5.10.0 surface (never hand-edited); the gap is tolerated only in
`Specs/Story431_SponsorSettingsAndRelease.cs` (`ThePackageSurfaceDiffVs5100IsEmpty`) and
`GenWave.Architecture.Tests/Specs/Story483_OneVersionLaw.cs` (`ScenarioNoContractChange`), by the
named, line-by-line allowlist `Support/PendingPublicationSurfaceAllowlist.cs`. Any addition not on
that list, or any removal at all, still fails.
🗑️ The next release cut regenerates this fixture from the newly published package, renames it, and
deletes the allowlist in the same PR.
