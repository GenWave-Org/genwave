using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using GenWave.Host.Options;

namespace GenWave.Host.Engine;

/// <summary>
/// <see cref="IEngineUptimeReader"/> over Liquidsoap's built-in <c>uptime</c> telnet command,
/// whose reply reads <c>1d 23h 42m 24s</c> (Liquidsoap 2.4, checked live). Short timeout: the
/// About pages wait on it.
/// </summary>
sealed partial class LiquidsoapUptimeReader(
    LiquidsoapOptions options,
    ILogger<LiquidsoapUptimeReader> log,
    TimeSpan? readTimeout = null) : IEngineUptimeReader
{
    readonly TimeSpan readTimeout = readTimeout ?? TimeSpan.FromSeconds(2);

    public async Task<TimeSpan?> ReadAsync(CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(readTimeout);
        try
        {
            return Parse(await LiquidsoapTelnet.SendAsync(options.Host, options.Port, "uptime", timeoutCts.Token));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            log.LogDebug(ex, "Engine uptime read failed; About shows it as unknown");
            return null;
        }
    }

    /// <summary>Parses the first line of the reply (<c>Nd HHh MMm SSs</c>); null for anything else.
    /// Public static so the format is spec-pinned directly.</summary>
    public static TimeSpan? Parse(string? reply)
    {
        var line = reply?.Split('\n', 2)[0].Trim() ?? "";
        var match = UptimePattern().Match(line);
        if (!match.Success)
            return null;

        int Part(int group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);
        return new TimeSpan(Part(1), Part(2), Part(3), Part(4));
    }

    [GeneratedRegex(@"\A(\d{1,6})d (\d{1,2})h (\d{1,2})m (\d{1,2})s\z")]
    private static partial Regex UptimePattern();
}
