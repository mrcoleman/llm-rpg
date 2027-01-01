using System.Globalization;
using System.Text.Json;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Story;

// One synchronous epilogue call in "epilogue" mode, expecting exactly
// one display_dialog with non-empty text. Any other reply, malformed
// JSON, a client throw, or bad input degrades to the deterministic
// fallback narration. Single attempt, no retries; Write never throws.
// The reply is parsed directly (ActionValidator is dialog-mode only).
// Call seed is SeededRng.Mix(input.Seed, 888), clear of the arc stream
// 999 and quest indices 0..7.

/// <summary>Input to one epilogue call: campaign seed and locked castle variant, party, day, defeated final boss, and story quest titles.</summary>
public sealed record EpilogueInput(long Seed, string CampaignName, string CastleVariantId,
    IReadOnlyList<string> PartyNames, int Day, string FinalBossName, IReadOnlyList<string> QuestTitles);

/// <summary>
/// Makes one <see cref="IArcCallClient.Request"/> call in <c>"epilogue"</c> mode and returns the reply's single non-empty <c>display_dialog</c> text, or the deterministic fallback narration otherwise. <see cref="Write"/> never throws and never retries.
/// </summary>
/// <remarks><see cref="Write"/> is synchronous and blocks while the model runs; callers MUST invoke it off the render thread.</remarks>
public static class EpilogueWriter
{

    /// <summary>Mix index for the epilogue call stream — clear of the arc stream (999) and quest indices (0..7).</summary>
    private const long EpilogueStreamIndex = 888;

    private const string EpilogueMode = "epilogue";

    private const string DisplayDialogType = "display_dialog";

    private const string TypeProperty = "type";

    private const string TextProperty = "text";

    private const string CastleVariantLineFormat = "{0}: {1}";

    private const string PartySeparator = ", ";

    private const string DefaultCampaignName = "(unnamed campaign)";

    private const string DefaultParty = "(no party)";

    private const string DefaultCastleDisplayName = "(unknown castle)";

    private const string DefaultFinalBossName = "(unknown foe)";

    /// <summary>Deterministic fallback narration template.</summary>
    private const string FallbackNarrationFormat =
        "The tale of {0} closes on day {1}: {2} stood before {3} and felled {4}. The castle remembers.";

    /// <summary>Writes the epilogue: one call in <c>"epilogue"</c> mode (seed <c>SeededRng.Mix(input.Seed, 888)</c>) returning the reply's sole non-empty <c>display_dialog</c> text, or the fallback narration on any bad reply, throw, null client, or invalid input. Never throws; single attempt.</summary>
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
        }

        return BuildFallback(campaignName, partyText, day, castleDisplayName, finalBossName);
    }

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

        // Unknown ids degrade instead of throwing.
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
