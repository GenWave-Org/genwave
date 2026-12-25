# Contributing to GenWave

Thanks for wanting to make GenWave better. Bug reports, fixes, and features are all welcome — a short issue describing what you want to change is the best first step for anything bigger than a small fix.

## 🏛️ Architecture governance

Thirteen laws, fourteen ids (L4 has two halves), enforced as fitness tests in `tests/GenWave.Architecture.Tests` (they run inside the normal `dotnet test GenWave.sln` — no separate CI lane). Full rationale for each: the per-law XML doc comments in that project (start at `Support/LawId.cs`) — the maintainer's own design notes (the governance issue, `gh-#398`) cover the same ground but live outside this repo.

| Law | Rule | Why |
|---|---|---|
| `L1` | Inner projects (`Core`, `Orchestration`, `Tts`, `Loudness`, `Context`, `Plugins`, `Ads`, `Memory`) reference no ASP.NET, Npgsql, or Dapper | Keeps the hexagon's inner logic host-agnostic and unit-testable without infrastructure |
| `L2` | Npgsql/Dapper appear only in `MediaLibrary`'s repository layer — composition-root construction is the *designed* exemption, and since the early debts were burned down it is the baseline's only kind of entry | One place owns SQL; connection-per-query safety stays auditable |
| `L3` | `HttpClient` (and the handler family it can be built from) is constructed **or acquired** (injected, factory-resolved) only at designated client seams | SSRF surface control — every outbound origin is enumerable |
| `L4-references` | `GenWave.Abstractions` references nothing beyond the BCL | The MIT NuGet contract is a product boundary; accidental deps become semver pain |
| `L4-immutability` | Every public type in `GenWave.Abstractions` carries no mutable public state (`init`-only properties and `readonly`/`const` fields are fine) | Same contract boundary — a settable property is an accidental behavior promise |
| `L5` | `GenWave.Host` contains no namespace from the reserved/graduated subsystem list | The Host graduation rule's tripwire: a forgotten graduation is a red test, not a review catch |
| `L6` | `GenWave.Abstractions` never references `GenWave.Core`; `GenWave.Memory` references no GenWave project but `Core` and `Abstractions`, and no production project but `GenWave.Host` references `Memory` | Misplaced seams are accidental API commitments; consumers reach Memory through Core ports, and Host is the composition root |
| `L7` | No production type outside the two named relays (`NormalizingTtsSynthesizer`, `FallbackTtsSynthesizer`) references `ITtsSynthesizer`'s context-less `SynthesizeAsync(string, string, CancellationToken)` overload directly | Every other caller must carry kind/rules/pace through `TtsRenderContext`, never silently drop them |
| `L8` | Outside `GenWave.Tts`, no production code calls `PronunciationRuleSet.Merge`/`MergeWithProvenance` or `PronunciationRuleProvider.BuildMerged` directly — `PronunciationsController`'s own `MergeWithProvenance` call (its display-only rules-table projection, never a render) is the one *designed* exemption | `PronunciationRuleResolver.ResolveForRender` is the one resolve seam for air and audition — parity is structural, not a coincidence two call sites agree on today |
| `L9` | Outside `AnnouncementsController` and `AnnouncementNowPlayingController`, no production type names `AnnounceTokenAuthenticationDefaults.SchemeName` inside an `[Authorize(AuthenticationSchemes = ...)]` list | A widened schemes list elsewhere would silently promote the HA announce token to full admin authority, with every other test still green |
| `L10` | No dependency cycles among `GenWave.*` namespaces (`Gh445_NamespaceCycleFreedom`) | A cycle is an accidental module merge |
| `L11` | Every `Skip=` string under `tests/` starts with `pending: T<n>`, `manual:`, `gate:` or `obsolete:` (`Story443_SkipPrefixLaw`) | The skip count then means pending, manual, or gated — never forgotten |
| `L12` | No engine slug from `tools/VoiceOff/engines/*.json` appears as a whole word in `tools/VoiceOff` code, comments included, and no Dockerfile or root `compose*.yaml` mentions VoiceOff. The data folders `engines/`, `cards/` and `script/` are allowed to name engines; code is not. The card page gets engine names from `/state`, never from its HTML (`Story501_VoiceOffSlugFence`, `Story529_SlugFenceDataFolders`) | A new engine is one JSON profile and one shim, with no C# change |
| `L13` | No class in `GenWave.Orchestration` declares an optional (defaulted) interface-typed constructor parameter — a seam a caller may leave unwired is a required nullable (`IFoo?`), so every call site states its choice (`OrchestrationConstructorSeams`, `Story460_TheOrchestratorAfter`) | A defaulted seam lets a caller silently run without a collaborator; the compiler should name every site that must choose |

Adoption is honest: violations that predate a law are named and dated in the suite's exemption baseline and the laws fail on NEW violations only — never add a baseline entry to make your own change green. (The five debt entries that shipped with adoption were burned down on 2026-08-13; only designed exemptions remain.)

**Seam placement** (issue `gh-#400`): "Does a third-party module need to implement or consume this? → `GenWave.Abstractions`. Else → `GenWave.Core/Abstractions`." Need means *demonstrated* need — a plausible future module is not a demonstrated need. Promotion on demonstrated need is cheap; demotion is a breaking change.

L3's designated seams are a named constant, not a list here: `HttpClientSeams.DesignatedSeams`. Likewise L7's relays and L8's exemption: `TtsSynthesizeContextSeam.DesignatedRelays` and `PronunciationResolveSeam.DesignatedExemptions`.

The station-table text pins ride beside L10 in the Architecture suite, not inside it: `Story405_L10PackTables` (db/45) pins its three create-table lines, the role-boundary ordering, and the L10 root-list sweep, while `Story431_L10Sponsor` (db/46) pins the create-table line, the unique-constraint clause, all three FK clauses, the db/06 mirror, the role boundary, and the L10 root-list sweep — so renaming or loosening one of those assertions without touching its pin goes red. A new station table added by a migration owes the same pin in the same pull request.

**Check `SEAMS.md`** before adding a new seam — extend or decorate an existing port over minting a near-duplicate; regenerate with `dotnet run --project tools/SeamIndexGenerator --configuration Release` (CI byte-diffs it against the committed file, building in Release like the drift check does).

**Nothing on the feeder push path may throw on artwork resolution.** `ArtworkUrlResolver.ResolveAsync` composes the ICY `url=` annotation for every track/segment push; a thrown exception there is a dead-air bug, not merely a bad annotation. The discipline is now three-component: the resolver itself, `PersonaAvatarTokenCache` (dj faces), and `StationImageCache` (the station image) — each of the two caches degrades a store fault to an honest "nothing to offer" (no face / no customization) rather than propagating, the same never-throws contract `DurationRehydrator` (Playout) carries for its own catalog read. Extend this list, don't grow a fourth independent throw-suppressing wrapper, if a future artwork source joins the push path.

## 📜 Contributor License Agreement (required)

GenWave Home is AGPL-3.0-only and always will be. Its development is funded by GenWave Business, a commercially licensed edition built on the same core. That model only works if the maintainer holds sufficient rights in every line of the core — so **every external contribution requires agreeing to the [Contributor License Agreement](CLA.md) before it can be merged**.

Signing is lightweight and one-time: a bot prompts on your first pull request and records your agreement in a comment. No paperwork. You keep full rights to use your own contributions for any other purpose.

## 🤖 AI-assisted development

GenWave is built openly with AI assistance — as a force multiplier for the people building it, not a replacement for them. Design decisions, reviews, and sign-offs are human; the repository's `.claude/` toolkit is part of the codebase and you're welcome to use it. You may use AI tools in your own contributions too, with the same deal we hold ourselves to: **you are responsible for what you submit.** It must meet the review bar, and you must have the right to contribute it under the CLA.

## 🛠️ Development

```bash
dotnet build GenWave.sln                                  # build
dotnet test GenWave.sln --filter "Category!=Integration"  # PR tier, what CI runs (no Docker; ffmpeg on PATH)
dotnet test GenWave.sln                                   # full suite (Docker + ffmpeg)
dotnet test tests/GenWave.Host.Tests -- xUnit.MaxParallelThreads=3   # Host suite alone on a small box
cd admin-ui && npm run typecheck && npm run lint && npm run typecheck:specs && npm test && npm run build && bash scripts/check-theme-link-order.sh  # admin UI checks, what CI runs
```

See the [README](README.md) for prerequisites and how to run the full stack.

## 🧪 Test tiers

| Tier | What | Filter | Where it runs |
|---|---|---|---|
| 1 | Every fact without the trait, including the fixture Postgres facts | `Category!=Integration` | Every PR (`ci.yml`) and every release tag (`release.yml`) |
| 2 | Needs more than Postgres: a Kokoro container, an ffmpeg stream capture, or a full compose stack | `Category=Integration` | `nightly.yml`, and by hand on a dev box. Facts that also carry `Requires=DevStack` need your running `./launch.sh` stack, so the nightly leaves them out and they run only by hand |
| 3 | `Skip="manual: …"` facts | `manual:` | By hand, checked by listening to the stream |

Every test class in a file that runs a repo script (`launch.sh`, `setup.sh`, `migrate.sh` and the like) carries `Category=Script`. It doesn't change which tier a test runs in; it is there so mutation testing can leave these tests out. Database migrations loaded into a test Postgres don't count.

## ✅ Pull requests

- One concern per PR; conventional-commit style messages (`feat:`, `fix:`, `docs:`, `chore:`).
- Build and tests green, zero compiler warnings.
- Match the surrounding code's conventions — nullable reference types, one type per file, no `!` null-forgiving operator in production code.
- Behavior changes need a test that fails without them.

## 🔐 Security issues

Please do not open public issues for suspected vulnerabilities — report them privately to the maintainer as described in [SECURITY.md](SECURITY.md).
