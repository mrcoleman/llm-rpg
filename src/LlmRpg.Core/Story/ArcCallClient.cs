namespace LlmRpg.Core.Story;

// Transport seam between Core arc generation and the model: raw JSON
// action-array text goes out; the Game-side adapter owns the engine, prompt
// schema block and grammar. Synchronous and blocking — callers must invoke
// generation off the render thread.

/// <summary>
/// One arc-generation call. <see cref="Seed"/> is
/// <c>SeededRng.Mix(SeededRng.Mix(campaignSeed, questIndex), attempt)</c>;
/// the adapter threads it into the sampler and appends the shared action
/// schema block to <see cref="SystemPrompt"/>.
/// </summary>
/// <param name="Mode">"chronicler" or "epilogue".</param>
public sealed record ArcCallRequest(
    string Mode,
    string SystemPrompt,
    string Context,
    long Seed,
    int MaxTokens = 512,
    bool AppendActionSchema = true,
    bool RequireJsonObject = false);

/// <summary>
/// Synchronous transport seam between Core arc generation and the model
/// adapter, which owns the inference engine.
/// </summary>
/// <remarks>
/// <see cref="Request"/> may block for the full model turn, so callers must
/// run it off the render/UI thread. It returns raw JSON action-array text
/// for the generator to parse and validate; transport, engine or model
/// failures throw and the generator retries within its attempt cap.
/// </remarks>
public interface IArcCallClient
{
    /// <summary>Performs one blocking generation call and returns raw JSON action-array text. Throws on transport failure; must be invoked off the render thread.</summary>
    string Request(ArcCallRequest request);
}
