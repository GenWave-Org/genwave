using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using GenWave.Tts;

namespace GenWave.Host.Api;

public sealed partial class PersonaController
{
    /// <summary>
    /// GET /api/personas/{id}/prompt (gh-#273): read-only view of the system prompt this DJ's breaks share, built by the same
    /// prompt builder the writer uses, with the live <c>Llm:MaxCopyChars</c> and sound tag offer. The parts that
    /// change per break are left out (see <see cref="DjPromptView"/>). 404 for an unknown id.
    /// </summary>
    [HttpGet("{id:long}/prompt")]
    public async Task<IActionResult> Prompt(
        long id, [FromServices] IOptionsMonitor<LlmOptions> llm, CancellationToken ct)
    {
        var persona = await personaStore.GetByIdAsync(id, ct);
        if (persona is null)
            return NotFound(NotFoundProblem(id));

        var card = await personaStore.GetCardByIdAsync(id, ct);
        var soundTags = HttpContext.RequestServices.GetService<ISoundTagOfferProvider>()?.Current;
        var system = DjPromptView.StandingSystemPrompt(persona, card, llm.CurrentValue.MaxCopyChars, soundTags);

        return Ok(new PersonaPromptDto(system, card?.Quirks.Count ?? 0));
    }
}

/// <summary>gh-#273: the shared system prompt and how many quirks the card offers each break a pick from.</summary>
public sealed record PersonaPromptDto(string SystemPrompt, int QuirkCount);
