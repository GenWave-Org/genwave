namespace GenWave.Tts;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// Suggests one ad brief for a sponsor (gh-#691): a premise and a tone, from one completion. The owner reads it in the add
/// form and decides whether to save it, so nothing here writes to the database. Recorded in <see cref="LlmCallRing"/>
/// under <see cref="LlmCallKind.AdBrief"/>. Never throws for anything short of the caller cancelling.
/// </summary>
public sealed class AdBriefSuggester(
    IHttpClientFactory httpClientFactory,
    IOptionsMonitor<LlmOptions> llmOptions,
    LlmCallRecorder recorder,
    IDegradationModeReader degradationMode,
    ILogger<AdBriefSuggester> logger,
    TimeProvider timeProvider)
{
    /// <summary>Longest premise kept. A longer one is cut at a word boundary.</summary>
    public const int MaxPremiseChars = 280;

    /// <summary>Longest tone kept. A longer one is dropped rather than cut.</summary>
    public const int MaxToneChars = 60;

    /// <summary>At most this many existing premises go into the prompt.</summary>
    const int MaxUsedPremises = 12;

    const int MaxTokens = 300;

    internal const string SystemPrompt =
        "You suggest one angle for a short, light-hearted radio ad. Reply with exactly two lines and nothing else:\n" +
        "PREMISE: one or two sentences describing the scene or idea the ad should paint. Not a script: no dialogue, no " +
        "speaker names, no phone numbers, no prices.\n" +
        "TONE: two to five words describing how it should sound.\n" +
        "Keep it friendly and suitable for all listeners. Never name a real brand, person or trademark other than the " +
        "sponsor itself.";

    public async Task<AdBriefSuggestResult> SuggestAsync(AdBriefSuggestRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);

        var cfg = llmOptions.CurrentValue;
        if (string.IsNullOrEmpty(cfg.Endpoint) || string.IsNullOrEmpty(cfg.Model))
            return new AdBriefSuggestResult.Failed("The station has no language model set up.", NoModel: true);

        var mode = degradationMode.CurrentMode;
        var userPrompt = BuildUserPrompt(request);
        var startedAt = timeProvider.GetUtcNow();

        try
        {
            using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(cfg.TimeoutSeconds), timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, budget.Token);
            var http = httpClientFactory.CreateClient(LlmCopyWriter.HttpClientName);
            var requestUri = EndpointUri.Combine(cfg.Endpoint, "/v1/chat/completions");
            var reply = await LlmCopyWriter.PostChatCompletionAsync(
                http, requestUri, cfg, SystemPrompt, userPrompt, MaxTokens, linked.Token);

            if (Parse(reply.Content) is not { } parsed)
            {
                return Reject(
                    "The model's reply had no premise.", LlmCallCause.MalformedResponse, request, userPrompt, reply.Content,
                    startedAt, mode, cfg.Model);
            }

            recorder.Record(
                request.SponsorName, SystemPrompt, userPrompt, reply.Content, startedAt, ElapsedMs(startedAt),
                LlmCallOutcome.Ok, statusDetail: null, mode, LlmCallCause.Success, cfg.Model, LlmCallKind.AdBrief);
            return parsed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            var (outcome, cause, detail) = LlmCopyWriter.ClassifyForRing(ex);
            recorder.Record(
                request.SponsorName, SystemPrompt, userPrompt, response: null, startedAt, ElapsedMs(startedAt),
                outcome, detail, mode, cause, cfg.Model, LlmCallKind.AdBrief);
            logger.LogInformation(
                "Brief suggestion failed (sponsor: {Sponsor}): {Detail}",
                request.SponsorName.ReplaceLineEndings(" "), detail.ReplaceLineEndings(" "));
            return new AdBriefSuggestResult.Failed("The language model didn't answer. Try again in a moment.", NoModel: false);
        }
    }

    AdBriefSuggestResult Reject(
        string reason, LlmCallCause cause, AdBriefSuggestRequest request, string userPrompt, string raw,
        DateTimeOffset startedAt, DegradationMode mode, string model)
    {
        recorder.Record(
            request.SponsorName, SystemPrompt, userPrompt, raw, startedAt, ElapsedMs(startedAt),
            LlmCallOutcome.Rejected, reason, mode, cause, model, LlmCallKind.AdBrief);
        logger.LogInformation("Brief suggestion rejected (sponsor: {Sponsor}): {Reason}", request.SponsorName.ReplaceLineEndings(" "), reason);
        return new AdBriefSuggestResult.Failed("The suggestion came back unusable. Try again.", NoModel: false);
    }

    internal static string BuildUserPrompt(AdBriefSuggestRequest request)
    {
        var lines = new List<string> { $"Sponsor: {OneLine(request.SponsorName)}" };
        if (!string.IsNullOrWhiteSpace(request.About)) lines.Add($"About them: {OneLine(request.About)}");
        if (!string.IsNullOrWhiteSpace(request.Tagline)) lines.Add($"Their tagline: {OneLine(request.Tagline)}");
        if (!string.IsNullOrWhiteSpace(request.HouseTone)) lines.Add($"Their usual tone: {OneLine(request.HouseTone)}");

        var used = request.UsedPremises.Where(p => !string.IsNullOrWhiteSpace(p)).Take(MaxUsedPremises).ToList();
        if (used.Count > 0)
        {
            lines.Add("Angles they already have (suggest something different):");
            lines.AddRange(used.Select(p => $"- {OneLine(p)}"));
        }

        return string.Join('\n', lines);
    }

    /// <summary>Reads the PREMISE and TONE lines, tolerating markdown bold and any case. <see langword="null"/> without a premise.</summary>
    internal static AdBriefSuggestResult.Suggested? Parse(string raw)
    {
        string? premise = null;
        string? tone = null;
        foreach (var rawLine in raw.Split('\n'))
        {
            var line = rawLine.Replace("*", "", StringComparison.Ordinal).Trim().TrimStart('-', ' ');
            if (ValueAfter(line, "PREMISE") is { } p && premise is null) premise = p;
            else if (ValueAfter(line, "TONE") is { } t && tone is null) tone = t;
        }

        if (string.IsNullOrWhiteSpace(premise))
            return null;

        tone = string.IsNullOrWhiteSpace(tone) || tone.Length > MaxToneChars ? null : tone.TrimEnd('.');
        return new AdBriefSuggestResult.Suggested(Cap(premise, MaxPremiseChars), tone);
    }

    static string? ValueAfter(string line, string label)
    {
        if (!line.StartsWith(label, StringComparison.OrdinalIgnoreCase)) return null;
        var rest = line[label.Length..].TrimStart();
        if (!rest.StartsWith(':')) return null;
        var value = rest[1..].Trim().Trim('"', '“', '”').Trim();
        return value.Length == 0 ? null : value;
    }

    static string Cap(string text, int max)
    {
        if (text.Length <= max) return text;
        var cut = text[..max];
        var space = cut.LastIndexOf(' ');
        return (space > max / 2 ? cut[..space] : cut).TrimEnd(',', ';', ' ') + "…";
    }

    static string OneLine(string text) => text.ReplaceLineEndings(" ").Trim();

    long ElapsedMs(DateTimeOffset startedAt) => (long)(timeProvider.GetUtcNow() - startedAt).TotalMilliseconds;
}
