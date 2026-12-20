namespace GenWave.PatterBench;

using GenWave.Core.Abstractions;
using GenWave.Core.Domain;
using GenWave.Core.TalkRules;
using GenWave.Memory;
using GenWave.TalkRules;
using GenWave.Tts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Builds a bench break's prompt the way the writer builds the one that airs (gh-#1169): every DJ-line rule found in GenWave.TalkRules
/// (<see cref="TalkRuleServiceCollectionExtensions.AddTalkRules(IServiceCollection)"/>, so a new rule joins the bench without an edit
/// here) shapes a snapshot of the break, and <see cref="BreakPromptComposer.ComposeAired"/> composes it. What the bench lacks stands in:
/// no memories (callbacks and never-mention offer nothing), no show flavour, no word changes, one DJ, and the run's own earlier copies as
/// the recent lines. The quirk pick and the self-name roll are the real ones over the run's seeded random.
/// <para>Two limits to know. Each rule's switch is its own default, not the switches the station saved. And the bench has no 7-day history,
/// so it always counts as too few lines: the varied-openers and usual-openers rules never apply.</para>
/// </summary>
internal sealed class AiredPromptShaper
{
    private const long PersonaId = 1;

    /// <summary>The gap between a bench DJ's earlier copies, as the time they were "written": a break every few minutes.</summary>
    private static readonly TimeSpan BreakInterval = TimeSpan.FromMinutes(4);

    private readonly PersonaCard card;
    private readonly ITalkRuleBook ruleBook;
    private readonly DjLineSnapshotSource snapshots = new(new BenchPosture(), new TaglineLedger());

    /// <param name="configure">Adds to the rules' services before the rule book is built; the specs add a rule that throws.</param>
    internal AiredPromptShaper(PersonaCard card, Random random, Action<IServiceCollection>? configure = null)
    {
        this.card = card;
        var personas = new BenchPersonas(PersonaId, card);
        var noMemory = new BenchNoMemory();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddSingleton<IPersonaStore>(personas);
        services.AddSingleton<IPersonaCardByIdSource>(personas);
        services.AddSingleton<IMemoryBreakGate>(noMemory);
        services.AddSingleton<IBreakCallbacks>(noMemory);
        services.AddSingleton<IMemoryRecallSource>(noMemory);
        services.AddSingleton<IShowFlavorLineSource>(NoOpShowFlavorLineSource.Instance);
        services.AddSingleton<ISelfNameRoll>(new BenchSelfNameRoll(random));
        services.AddSingleton<ITaglineLedger, TaglineLedger>();
        services.AddSingleton<IQuirkSelector>(new QuirkSelector(new BenchSpendLedger(), random));
        services.AddTalkRules();
        configure?.Invoke(services);
        ruleBook = services.BuildServiceProvider().GetRequiredService<ITalkRuleBook>();
    }

    /// <summary>The prompt for <paramref name="request"/> after <paramref name="earlierCopies"/> (oldest first) have aired.</summary>
    internal async Task<BreakPrompt> ComposeAsync(
        SegmentRequest request, IReadOnlyList<string> earlierCopies, int maxCopyChars, CancellationToken ct)
    {
        var now = request.LocalNow;
        var shift = ShiftKey.Unscheduled(PersonaId, DateOnly.FromDateTime(now.Date));
        var aired = request with { PersonaId = PersonaId, ShiftKeyText = shift.ToString() };
        var rows = RowsOf(earlierCopies, shift, now);
        var newest = rows.Take(Math.Max(LlmCopyWriter.RepetitionWindow, LlmPromptBuilder.RecentLinesInPrompt)).ToList();
        // The writer reads the last hour AND the newest rows and merges them. This equals that union only because the newest rows
        // (10, one break every 4 minutes) fit inside the 60-minute window; change either number and the bench needs the union too.
        var inWindow = rows.Where(row => now - row.WrittenAt <= ITaglineLedger.RollingWindow).ToList();

        var render = new DjLineRulesRender(
            new DjLineSnapshotInput(aired, 1, string.Empty, PersonaId, card.Name, card, null, null, "UTC", newest, inWindow, []),
            TasteNotes: null, PreviousTasteNotes: null, ExtraLineTaken: false,
            OffersRecentLines: LlmPromptBuilder.HasPersonaSection(null, card));
        var before = DjLineRulesFlow.BeforeShaping(await snapshots.BuildAsync(render.Input, ct), render, hiddenOpeners: null);
        var shaping = await ruleBook.ShapeAsync(before, ct);
        if (shaping.CouldNotShape.Count > 0)
        {
            // The rule book swallows a throwing shaper and only names it here; a bench prompt missing a rule's note is not the prompt that airs.
            throw new InvalidOperationException(
                $"The bench could not shape the prompt: {string.Join(", ", shaping.CouldNotShape)} threw.");
        }

        return BreakPromptComposer.ComposeAired(aired, null, card, maxCopyChars, now, shaping);
    }

    /// <summary>The DJ's earlier copies as stored rows, newest first. The order matters: the caller's
    /// <c>Take(N)</c> must keep the newest N, the same rows the writer's <c>RecentAsync</c> returns.</summary>
    private static List<UtteranceEntry> RowsOf(IReadOnlyList<string> copies, ShiftKey shift, DateTimeOffset now) =>
        copies
            .Select((text, index) => new UtteranceEntry(
                index + 1, PersonaId, null, UtteranceKind.Patter, nameof(SegmentKind.LeadIn), shift, text, false,
                now - BreakInterval * (copies.Count - index), null))
            .Reverse()
            .ToList();
}
