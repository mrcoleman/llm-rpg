namespace LlmRpg.Core.Story;

// The arc-generation transport seam (M6 T1.2, D1/D2, spec §6.2/§6.4/§13.8):
// the only thing the Core-side Chronicler generator and epilogue writer know
// about the model. Raw JSON action-array text (§13.2 schema) goes out; the
// Game-side adapter (T2.1) owns the engine, prompt schema block and grammar.
// The seam stays SYNCHRONOUS (D2 — IArcGenerator.Generate is the existing
// blocking contract); the adapter blocks on the calling thread, so callers
// MUST invoke generation off the render thread.

/// <summary>
/// One arc-generation call request across the <see cref="IArcCallClient"/>
/// seam (M6 T1.2, D1/D2): the mode, the composed system prompt, the rendered
/// context and the per-call sampling seed (D6 —
/// <c>Seed = SeededRng.Mix(SeededRng.Mix(campaignSeed, questIndex), attempt)</c>,
/// with attempt 0 being the spec's base seed). The adapter threads
/// <see cref="Seed"/> into the model sampler and appends the shared action
/// schema block to <see cref="SystemPrompt"/>.
/// </summary>
/// <param name="Mode">"chronicler" or "epilogue" (§13.8).</param>
/// <param name="SystemPrompt">The system prompt for the mode.</param>
/// <param name="Context">The rendered per-call context.</param>
/// <param name="Seed">The per-call sampling seed (D6).</param>
public sealed record ArcCallRequest(
    string Mode,
    string SystemPrompt,
    string Context,
    long Seed,
    int MaxTokens = 512,
    bool AppendActionSchema = true);

/// <summary>
/// The synchronous transport seam between Core's arc domain and the model
/// adapter (M6 T1.2, D1/D2). The implementation owns the inference engine;
/// Core stays zero-dependency and headless tests script a fake client.
/// </summary>
/// <remarks>
/// <para>
/// <b>D2 threading contract:</b> <see cref="Request"/> is synchronous and
/// MAY block for the full model turn (minutes on CPU, §13.1/R3). Callers
/// MUST run model-backed generation off the render/UI thread; the Game-side
/// adapter fulfills the request on the calling thread and returns raw reply
/// text.
/// </para>
/// <para>
/// <b>Failure contract:</b> the returned string is raw JSON action-array
/// text (§13.2 schema) — the generator parses and validates it. Transport,
/// engine or model failures throw; the generator catches and retries the
/// call (D6, <c>MaxAttempts = 3</c>) and reports exhaustion as
/// <see cref="ChroniclerGenerationException"/>.
/// </para>
/// </remarks>
public interface IArcCallClient
{
    /// <summary>
    /// Performs one blocking generation call and returns raw JSON
    /// action-array text (§13.2 schema). Throws on transport failure — the
    /// generator retries within its attempt cap (D6). MUST be invoked off the
    /// render thread (D2).
    /// </summary>
    /// <param name="request">The mode, system prompt, context and sampling seed.</param>
    /// <returns>The raw reply text to parse.</returns>
    string Request(ArcCallRequest request);
}
