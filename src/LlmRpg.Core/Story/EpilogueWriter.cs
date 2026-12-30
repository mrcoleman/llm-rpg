using System.Globalization;
using System.Text.Json;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// EpilogueWriter (M6 T1.3, spec §6.4, §13.8, Appendix A.7/A.10; D9): the
// ending's single Chronicler call. One synchronous IArcCallClient request in
// "epilogue" mode (D1/D2 — callers run it off the render thread), expecting
// EXACTLY ONE display_dialog action with non-empty text; that text is the
// Ruler's closing narration. Zero/multiple/other actions, malformed JSON, a
// client throw or any bad input degrade to the deterministic fallback
// narration (ONE constants-block template referencing campaign name, joined
// party names, day count, castle display name and final boss name — §6.4).
// Single attempt, no retries (D9), and Write NEVER throws.
//
// Parse step (reconciled at dispatch): ActionValidator is DIALOG-mode only,
// so the epilogue parses its reply directly with System.Text.Json against
// the §13.2 action-array shape ("type": "display_dialog", "text": string) —
// the same wire shape T1.2's ChroniclerArcGenerator parses.
//
// The call seed is SeededRng.Mix(input.Seed, 888) — this writer's own stream
// index, clear of the arc stream 999 and the quest indices 0..7.

/// <summary>
/// The input to one §6.4 epilogue call (M6 T1.3, D9): the campaign seed, the
/// campaign and locked castle-variant names, the party, the campaign day, the
/// defeated final boss and the story quest titles.
/// </summary>
/// <param name="Seed">The campaign seed (the writer derives its call seed via <see cref="SeededRng.Mix"/>).</param>
/// <param name="CampaignName">The campaign name.</param>
/// <param name="CastleVariantId">The locked castle-variant catalog id.</param>
/// <param name="PartyNames">The party members' names (each referenced by the narration).</param>
/// <param name="Day">The campaign day count.</param>
/// <param name="FinalBossName">The defeated final boss's display name.</param>
/// <param name="QuestTitles">The story quest titles, in arc order.</param>
public sealed record EpilogueInput(long Seed, string CampaignName, string CastleVariantId,
    IReadOnlyList<string> PartyNames, int Day, string FinalBossName, IReadOnlyList<string> QuestTitles);

/// <summary>
/// The §6.4/§13.8 epilogue writer (M6 T1.3, D9): makes ONE
/// <see cref="IArcCallClient.Request"/> call in <c>"epilogue"</c> mode,
/// returns the text of the reply's single <c>display_dialog</c> action when
/// the reply is exactly one non-empty dialog, and otherwise returns the
/// deterministic fallback narration. <see cref="Write"/> never throws and
/// never retries.
/// </summary>
/// <remarks>
/// <b>D2 threading contract:</b> <see cref="Write"/> is synchronous and
/// blocks while <see cref="IArcCallClient.Request"/> runs the model turn.
/// Model-backed callers MUST invoke it off the render thread; the Game-side
/// adapter fulfills the request on the calling thread.
/// </remarks>
public static class EpilogueWriter
{
    // ==================================================================
    // Tunables — ONE constants block (D9).
    // ==================================================================

    /// <summary>
    /// The <see cref="SeededRng.Mix"/> index for the epilogue call stream —
    /// clear of the arc stream (999) and the quest indices (0..7).
    /// </summary>
    private const long EpilogueStreamIndex = 888;

    /// <summary>The epilogue call mode (§13.8).</summary>
    private const string EpilogueMode = "epilogue";

    /// <summary>The single accepted reply action type (§6.4/§13.8).</summary>
    private const string DisplayDialogType = "display_dialog";

    /// <summary>The JSON action discriminator property (§13.2).</summary>
    private const string TypeProperty = "type";

    /// <summary>The display_dialog text property (§13.2).</summary>
    private const string TextProperty = "text";

    /// <summary>The castle-variant context line format: id + display name.</summary>
    private const string CastleVariantLineFormat = "{0}: {1}";

    /// <summary>The separator joining party names in the fallback narration.</summary>
    private const string PartySeparator = ", ";

    /// <summary>Fallback campaign name when the input omits one.</summary>
    private const string DefaultCampaignName = "(unnamed campaign)";

    /// <summary>Fallback party text when the input has no usable names.</summary>
    private const string DefaultParty = "(no party)";

    /// <summary>Fallback castle display name when the id is missing/unknown.</summary>
    private const string DefaultCastleDisplayName = "(unknown castle)";

    /// <summary>Fallback final boss name when the input omits one.</summary>
    private const string DefaultFinalBossName = "(unknown foe)";

    /// <summary>
    /// The deterministic fallback narration template (§6.4): campaign name,
    /// day count, joined party names, castle display name, final boss name.
    /// </summary>
    private const string FallbackNarrationFormat =
        "The tale of {0} closes on day {1}: {2} stood before {3} and felled {4}. The castle remembers.";

    /// <summary>
    /// Writes the §6.4 epilogue (M6 T1.3, D9): performs ONE
    /// <see cref="IArcCallClient.Request"/> call in <c>"epilogue"</c> mode
    /// (seed <c>SeededRng.Mix(input.Seed, 888)</c>) and returns the text of
    /// the reply's sole non-empty <c>display_dialog</c> action. Zero, multiple
    /// or other actions, malformed JSON, a client throw, a null client or any
    /// invalid/null input degrade to the deterministic fallback narration.
    /// NEVER throws; single attempt, no retries.
    /// </summary>
    /// <param name="client">The arc transport seam (D1/D2); may be null (fallback).</param>
    /// <param name="input">The epilogue input; may be null (fallback).</param>
    /// <returns>The Ruler's closing narration (replies) or the fallback narration.</returns>
    public static string Write(IArcCallClient client, EpilogueInput input)
    {
        string campaignName = DefaultCampaignName;
        string partyText = DefaultParty;
        string castleDisplayName = DefaultCastleDisplayName;
        int day = 0;
        string finalBossName = DefaultFinalBossName;

        try
        {
            if (input is not null)
            {
                campaignName = NormalizeText(input.CampaignName, DefaultCampaignName);
                finalBossName = NormalizeText(input.FinalBossName, DefaultFinalBossName);
                day = input.Day;

                IReadOnlyList<string> partyNames = NormalizeNames(input.PartyNames);
                IReadOnlyList<string> questTitles = NormalizeNames(input.QuestTitles);
                (castleDisplayName, string castleVariantLine) = ResolveCastle(input.CastleVariantId);
                partyText = partyNames.Count > 0
                    ? string.Join(PartySeparator, partyNames)
                    : DefaultParty;

                if (client is not null)
                {
                    string context = ChroniclerPrompts.EpilogueContext(
                        campaignName,
                        castleVariantLine,
                        partyNames,
                        day,
                        finalBossName,
                        questTitles);

                    long callSeed = SeededRng.Mix(input.Seed, EpilogueStreamIndex);
                    var request = new ArcCallRequest(
                        EpilogueMode,
                        ChroniclerPrompts.EpilogueSystemPrompt,
                        context,
                        callSeed);

                    // D9: single attempt — a client throw degrades straight to fallback.
                    string? reply;
                    try
                    {
                        reply = client.Request(request);
                    }
                    catch (Exception)
                    {
                        reply = null;
                    }

                    if (TryExtractDialogText(reply, out string? dialogText))
                    {
                        return dialogText!;
                    }
                }
            }
        }
        catch (Exception)
        {
            // D9: never propagate — fall through to the deterministic fallback.
        }

        return BuildFallback(campaignName, partyText, day, castleDisplayName, finalBossName);
    }

    // ---- Input normalization (null/blank/bad input degrades, never throws) ----

    private static string NormalizeText(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();

    private static IReadOnlyList<string> NormalizeNames(IReadOnlyList<string>? names)
    {
        if (names is null || names.Count == 0)
        {
            return [];
        }

        var normalized = new List<string>(names.Count);
        foreach (string? name in names)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                normalized.Add(name.Trim());
            }
        }

        return normalized;
    }

    private static (string DisplayName, string ContextLine) ResolveCastle(string? castleVariantId)
    {
        string id = castleVariantId?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            return (DefaultCastleDisplayName, DefaultCastleDisplayName);
        }

        // Guard the catalog lookup: unknown ids degrade instead of throwing.
        CastleVariant? castle = CastleCatalog.All.FirstOrDefault(v => v.Id == id);
        if (castle is null)
        {
            return (id, id);
        }

        return (castle.DisplayName, string.Format(
            CultureInfo.InvariantCulture, CastleVariantLineFormat, castle.Id, castle.DisplayName));
    }

    private static string BuildFallback(string campaignName, string partyText, int day,
        string castleDisplayName, string finalBossName)
    {
        string template = ThemePackRegistry.Current.Story.EpilogueFallback;
        return template
            .Replace("{campaign_name}", campaignName, StringComparison.Ordinal)
            .Replace("{day}", day.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("{party}", partyText, StringComparison.Ordinal)
            .Replace("{castle}", castleDisplayName, StringComparison.Ordinal)
            .Replace("{final_boss}", finalBossName, StringComparison.Ordinal);
    }

    // ---- Reply parsing: exactly one non-empty display_dialog, else fallback ----

    private static bool TryExtractDialogText(string? rawJsonArray, out string? dialogText)
    {
        dialogText = null;
        if (string.IsNullOrWhiteSpace(rawJsonArray))
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(rawJsonArray);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() != 1)
            {
                return false;
            }

            JsonElement action = root[0];
            if (action.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (!TryGetString(action, TypeProperty, out string? type)
                || !string.Equals(type, DisplayDialogType, StringComparison.Ordinal))
            {
                return false;
            }

            if (!TryGetString(action, TextProperty, out string? text)
                || string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            dialogText = text.Trim();
            return true;
        }
        catch (Exception)
        {
            // Malformed JSON / unexpected probe failure degrades to fallback.
            return false;
        }
    }

    private static bool TryGetString(JsonElement element, string property, out string? value)
    {
        value = null;
        if (!element.TryGetProperty(property, out JsonElement propertyElement)
            || propertyElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = propertyElement.GetString();
        return true;
    }
}
