using System.Data.Common;
using GenWave.Core.Logging;
using GenWave.Core.TalkRules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GenWave.Host.Api;

/// <summary>
/// Admin API for the overused-words list (SPEC F221.14-F221.16: every route needs admin auth, as Settings): the list, add, remove
/// and last week's usage of an entry. A store that cannot be read is a 503, never a wrong list shown as the true one.
/// </summary>
[ApiController]
[Route("api/talk-words")]
[AdminSurface]
[Authorize(Policy = AuthorizationPolicies.Settings)]
public sealed class TalkWordsController(
    ITalkWordEditor editor,
    ITalkWordUsage usage,
    ILogger<TalkWordsController> logger) : ControllerBase
{
    /// <summary>GET /api/talk-words — every entry on the list, shipped or added, and the shipped entries the owner removed.</summary>
    [HttpGet]
    public Task<IActionResult> List(CancellationToken ct) =>
        Guarded("read the list", async () =>
        {
            var listing = await editor.ReadAsync(ct);
            return Ok(new TalkWordsResponse(
                listing.OnTheList.Select(entry => new TalkWordEntryDto(entry.Text, entry.Shipped)).ToList(),
                listing.RemovedShipped.ToList()));
        });

    /// <summary>POST /api/talk-words <c>{ "entry": "..." }</c> — adds an entry or puts a removed shipped one back; 200 either way, and for one already there; 400 with the editor's reason.</summary>
    [HttpPost]
    [Consumes("application/json")]
    public Task<IActionResult> Add([FromBody] TalkWordRequest request, CancellationToken ct) =>
        Guarded("add an entry", async () =>
        {
            // The editor bounds the text before tidying and gives the plain reason for an empty one.
            var result = await editor.AddAsync(request.Entry ?? string.Empty, ct);
            if (result.Outcome == TalkWordAddOutcome.Refused)
            {
                return Invalid(result.Reason ?? "That entry cannot be added.");
            }

            if (result.Outcome == TalkWordAddOutcome.Added)
            {
                logger.LogInformation("Overused words entry added: {Entry}", LogSanitize.Strip(result.Entry));
                return Ok(new TalkWordAddResponse(result.Entry, TalkWordAddResponse.Added));
            }

            return Ok(new TalkWordAddResponse(result.Entry, TalkWordAddResponse.AlreadyThere));
        });

    /// <summary>DELETE /api/talk-words/{entry} — removes an entry (url-encoded, it may hold spaces); 404 when it is not on the list.</summary>
    [HttpDelete("{entry}")]
    public Task<IActionResult> Remove(string entry, CancellationToken ct) =>
        Guarded("remove an entry", async () =>
        {
            var result = await editor.RemoveAsync(entry, ct);
            if (result == TalkWordRemoveResult.NotOnTheList)
            {
                return NotFound();
            }

            logger.LogInformation("Overused words entry removed: {Entry}", LogSanitize.Strip(entry));
            return NoContent();
        });

    /// <summary>GET /api/talk-words/usage?entry=... — how often the entry aired in the last 7 days. The entry need not be on the list; one with no words is a 400.</summary>
    [HttpGet("usage")]
    public Task<IActionResult> Usage([FromQuery] string? entry, CancellationToken ct) =>
        Guarded("count how often the entry aired", async () =>
        {
            var counted = await usage.UsageAsync(entry ?? string.Empty, ct);
            if (counted.Reason is { } reason)
            {
                return Invalid(reason);
            }

            return Ok(new TalkWordUsageResponse(
                counted.Entry,
                counted.LinesWithEntry,
                counted.LinesChecked,
                counted.Djs,
                counted.Examples.Select(example => new TalkWordExampleDto(example.Said, example.Speaker)).ToList()));
        });

    private async Task<IActionResult> Guarded(string doing, Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (DbException ex) when (!HttpContext.RequestAborted.IsCancellationRequested)
        {
            // Fail closed: an error, never a list that may not match what is stored. Only a database failure; a bug surfaces as itself.
            logger.LogWarning(ex, "Overused words: could not {Doing}", doing);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = $"Could not {doing}: the database had a problem.",
            });
        }
    }

    private ObjectResult Invalid(string detail) =>
        new(new ProblemDetails { Status = StatusCodes.Status400BadRequest, Title = "Validation error.", Detail = detail })
        {
            StatusCode = StatusCodes.Status400BadRequest,
        };
}
