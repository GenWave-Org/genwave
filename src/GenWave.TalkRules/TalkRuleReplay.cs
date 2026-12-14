using GenWave.Core.TalkRules;
using Microsoft.Extensions.Logging;

namespace GenWave.TalkRules;

/// <summary>
/// Re-judges stored snapshots with today's rules (SPEC F220.26, F220.30). Pure over the store read: no LLM call, no write,
/// no switch lookup. It judges every registered judge whose <see cref="ITalkRule.CanCover"/> includes a row's kind, switched on or
/// not (a stored verdict is recorded for off rules too), so a rule can be checked against last week before it is switched on.
/// The log is read a keyset page at a time, never in one piece.
/// <para>A row whose <see cref="TalkCheckRecord.Cleaned"/> is null had nothing judged when it was written (its verdicts are empty although a snapshot
/// is kept), so it is skipped before any tally: re-judging it would report a change with no rule change.</para>
/// <para>A change is a rule whose replayed flag differs from the one stored on the row (a rule with no stored verdict counts as stored null).</para>
/// </summary>
public sealed class TalkRuleReplay(
    IEnumerable<ITalkRule> rules,
    ITalkCheckStore store,
    ILogger<TalkRuleReplay> logger) : ITalkRuleReplay
{
    private const int PageSize = ITalkCheckStore.MaxPageSize;

    private readonly IReadOnlyList<IJudgingTalkRule> judges =
        rules.OfType<IJudgingTalkRule>().OrderBy(rule => rule.Id, StringComparer.Ordinal).ToList();

    public async ValueTask<TalkReplayReport> ReplayAsync(TalkReplayRequest request, CancellationToken ct)
    {
        var tally = new Tally(judges.Where(judge => (judge.CanCover & request.Kinds) != TalkKinds.None).Select(judge => judge.Id));
        var changes = new List<TalkVerdictChange>();

        long afterId = 0;
        while (true)
        {
            var page = await store.ReadPageAsync(request.Since, afterId, PageSize, ct);
            if (page.Count == 0)
            {
                break;
            }

            foreach (var entry in page)
            {
                if (entry.Record.Cleaned is null || !request.Kinds.HasFlag(entry.Record.Snapshot.Kind))
                {
                    continue;
                }

                CompareStored(entry, Rejudge(entry.Record.Snapshot, tally), changes);
            }

            afterId = page[^1].Id;
        }

        return new TalkReplayReport(
            new TalkList<TalkRuleReplayCount>(tally.Counts()), new TalkList<TalkVerdictChange>(changes));
    }

    private List<(string RuleId, RuleFlag? Flag)> Rejudge(TalkSnapshot snapshot, Tally tally)
    {
        var results = new List<(string, RuleFlag?)>();
        foreach (var judge in judges.Where(judge => judge.CanCover.HasFlag(snapshot.Kind)))
        {
            var flag = JudgeSafely(judge, snapshot);
            tally.Add(judge.Id, flag is not null);
            results.Add((judge.Id, flag));
        }

        return results;
    }

    private static void CompareStored(TalkCheckEntry entry, List<(string RuleId, RuleFlag? Flag)> replayed, List<TalkVerdictChange> changes)
    {
        foreach (var (ruleId, flag) in replayed)
        {
            var stored = StoredFlag(entry, ruleId);
            if (!Equals(stored, flag))
            {
                changes.Add(new TalkVerdictChange(entry.Id, ruleId, stored, flag));
            }
        }
    }

    private static RuleFlag? StoredFlag(TalkCheckEntry entry, string ruleId) =>
        entry.Record.Verdicts.FirstOrDefault(verdict => verdict.RuleId == ruleId)?.Flag;

    private RuleFlag? JudgeSafely(IJudgingTalkRule judge, TalkSnapshot snapshot)
    {
        try
        {
            return judge.Judge(snapshot);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Talk rule {RuleId} threw while replaying; counted as a flag", judge.Id);
            return new RuleFlag(TalkRuleBook.CouldNotCheck, TalkRuleBook.CouldNotCheckAsk, string.Empty);
        }
    }

    private sealed class Tally(IEnumerable<string> ruleIds)
    {
        private readonly SortedDictionary<string, (int Checked, int Flagged)> counts =
            new(ruleIds.ToDictionary(id => id, _ => (0, 0)), StringComparer.Ordinal);

        public void Add(string ruleId, bool flagged)
        {
            var (seen, flags) = counts[ruleId];
            counts[ruleId] = (seen + 1, flags + (flagged ? 1 : 0));
        }

        public IEnumerable<TalkRuleReplayCount> Counts() =>
            counts.Select(pair => new TalkRuleReplayCount(pair.Key, pair.Value.Checked, pair.Value.Flagged));
    }
}
