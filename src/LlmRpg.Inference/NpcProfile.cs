namespace LlmRpg.Inference;

/// <summary>
/// An NPC the dialogue engine can talk to: identity, persona (rendered as the
/// conversation's system message — Raon's ChatML template supports the system
/// role), and canned fallback lines used when no model is available. The M3
/// phase-2 fields (D5 — trailing optional params; every existing 3-arg/2-arg
/// call site keeps compiling): a stable id, the §13.3 prompt's role/tone
/// clauses, and the §16 thinking flavor line.
/// </summary>
/// <param name="Name">Display name (for logs/UI).</param>
/// <param name="Persona">
/// System-prompt persona, e.g. "You are Maren, a weathered blacksmith in a
/// small coastal town. Stay in character." Persona and opinion framing; the
/// length rule lives in <see cref="PromptTemplates.DialogLengthRule"/> (M8
/// story/dialogue depth — 3–6 sentences, under 120 words, own point of view).
/// </param>
/// <param name="CannedLines">
/// Fallback lines served when the model is unavailable (init failure or
/// runtime error). Cycled in order; the engine never blocks on them.
/// </param>
/// <param name="Id">
/// Stable NPC id (§7.1 — e.g. <c>castle_ruler</c>): the engine registry keys
/// on <c>Id ?? Name</c> (T2.7 implements the keying; today the registry keys
/// on <c>Name</c>) and dialog persistence keys on <c>Id</c> (§5.2's
/// <c>dialog/&lt;npc_id&gt;.json</c>). Null/empty degrades to <see cref="Name"/>.
/// </param>
/// <param name="Role">
/// The NPC's role in town (e.g. "Guildmaster") — §13.3's prompt renders it as
/// a ", {role}" clause after the name (D5); null/empty simply omits the clause
/// (<see cref="PromptTemplates.DialogSystemPrompt"/>).
/// </param>
/// <param name="ToneHint">
/// Tone-of-voice hint (e.g. "gruff but warm") — §13.3's prompt renders it as
/// "Speak in your voice: {tone_hint}." (D5); null/empty drops the clause but
/// keeps the length rule (<see cref="PromptTemplates.DialogSystemPrompt"/>).
/// </param>
/// <param name="ThinkingFlavor">
/// The §16 "&gt;3 s" in-character flavor line shown while Raon thinks (e.g.
/// "Bran squints at the map…") — presentation sugar for the dialog scene,
/// NOT model reasoning (§13.1: reasoning never reaches stream/history). The
/// roster (T2.4) supplies it, the dialog scene (T3.3) consumes it; §13.3's
/// system prompt never renders it.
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
