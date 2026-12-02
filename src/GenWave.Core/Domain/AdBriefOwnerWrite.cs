namespace GenWave.Core.Domain;

/// <summary>What an owner-only brief edit or delete did (gh-#704). Pack briefs are read-only, because a
/// pack reinstall refreshes them in place; <see cref="PackOwned"/> is the refusal.</summary>
public enum AdBriefOwnerWriteOutcome
{
    Done,
    NotFound,
    PackOwned,
    /// <summary>The edited premise repeats another brief of the same sponsor (the
    /// <c>(sponsor_id, premise_key)</c> unique key).</summary>
    DuplicatePremise,
}

/// <summary>An owner-only brief write's outcome; <see cref="Brief"/> is the updated row on an edit's
/// <see cref="AdBriefOwnerWriteOutcome.Done"/>, otherwise <see langword="null"/>.</summary>
public sealed record AdBriefOwnerWrite(AdBriefOwnerWriteOutcome Outcome, AdBrief? Brief = null);
