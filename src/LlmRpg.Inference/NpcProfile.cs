namespace LlmRpg.Inference;

/// <summary>
/// NPC the dialogue engine can talk to: identity, persona (rendered as the
/// conversation's system message), and canned fallback lines. Optional
/// trailing params add a stable id, role/tone prompt clauses, and a
/// thinking flavor line.
/// </summary>
/// <param name="Name">Display name (for logs/UI).</param>
/// <param name="Persona">
/// System-prompt persona. The length rule lives in
/// <see cref="PromptTemplates.DialogLengthRule"/>.
/// </param>
/// <param name="CannedLines">
/// Fallback lines served when the model is unavailable; cycled in order.
/// </param>
/// <param name="Id">
/// Stable NPC id (e.g. <c>castle_ruler</c>): the registry keys on
/// <c>Id ?? Name</c> and dialog persistence on <c>Id</c>. Null/empty
/// degrades to <see cref="Name"/>.
/// </param>
/// <param name="Role">
/// Role in town (e.g. "Guildmaster") — rendered as a ", {role}" clause;
/// null/empty omits it.
/// </param>
/// <param name="ToneHint">
/// Tone-of-voice hint (e.g. "gruff but warm") — rendered as
/// "Speak in your voice: {tone_hint}."; null/empty drops the clause.
/// </param>
/// <param name="ThinkingFlavor">
/// In-character flavor line shown while thinking (e.g. "Bran squints at
/// the map…") — presentation only; never rendered into the system prompt.
/// </param>
public sealed record NpcProfile(
    string Name,
    string Persona,
    IReadOnlyList<string> CannedLines,
    string? Id = null,
    string? Role = null,
    string? ToneHint = null,
    string? ThinkingFlavor = null)
{
    public NpcProfile(string name, string persona)
        : this(name, persona, [])
    {
    }
}
