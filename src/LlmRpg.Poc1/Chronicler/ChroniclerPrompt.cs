using System.Text;
using LlmRpg.Core.Dungeons;
using LlmRpg.Inference;

namespace LlmRpg.Poc1.Chronicler;

// T6.1 — the Chronicler system prompt + NPC profile (POC 1 Phase 6, spec
// Appendix A.7 §6.1–§6.3). The Chronicler authors a campaign's story arc:
// the first action picks the castle variant via the reserved set_flag
// (castle_variant, value = catalog id) and writes quest 1; the final
// quest carries a boss_id from the final dungeon theme's boss pool (§6.2).
//
// CATALOG SOURCES (orchestrator clarification 2): every catalog portion
// below is derived PROGRAMMATICALLY from CastleCatalog.All /
// ThemeCatalog.V1 / BossCatalog.ForTheme — ids, display names, tones and
// the per-theme boss/item pools — so the prompt structurally contains all
// 8 variant ids and all 9 boss ids and cannot drift from the catalogs.
// Only the persona, reply-contract and rules prose are literal. The
// starter theme is ThemeCatalog.V1[0] (crypt, §15.7) — derived, not
// hard-coded.
//
// REPLY CONTRACT: mirrors the spec's action schema (§11.3 worked example /
// §13.3 skeleton) restricted to the Chronicler subset — set_flag /
// add_quest / create_dungeon — the shape T6.2's parser will deserialize.
// The level-curve rule quotes §12.3 / Appendix A.4 (the formula behind
// LevelScaling.StoryLevel: clamp(3 + 6·k, 3, 100)).
//
// NO runtime wiring here (orchestrator clarification 6): T6.3 wires
// ChroniclerProfile into CreateCommand behind --chronicler (D7). The
// profile is static/pure — no engine state; the canned lines are short
// in-persona fallbacks served when no model is available (T6.3 then falls
// back to the stub arc).

internal static class ChroniclerPrompt
{
    /// <summary>
    /// Builds the full Chronicler system prompt: persona, premise,
    /// requested arc length, castle variant catalog, theme + boss/item
    /// pools, the JSON reply contract and the rules.
    /// </summary>
    /// <param name="premise">
    /// The campaign premise; null/blank renders the improvisation
    /// placeholder.
    /// </param>
    /// <param name="arcLength">The requested number of quests.</param>
    internal static string Build(string premise, int arcLength)
    {
        var sb = new StringBuilder();

        // ---- Persona (literal) ----
        sb.AppendLine(
            "You are the Chronicler, the campaign's story architect. You author "
            + "the story arc of a new campaign: a chain of quests, each covering "
            + "one dungeon, chained by narrative consequence; every story quest "
            + "is given by the castle Ruler.");
        sb.AppendLine();

        // ---- Parameters: premise + requested arc length ----
        sb.AppendLine("Campaign premise:");
        sb.AppendLine(string.IsNullOrWhiteSpace(premise)
            ? "(none given - improvise an opening that fits the chosen castle's tone)"
            : premise.Trim());
        sb.AppendLine();
        sb.AppendLine(
            $"Requested arc length: exactly {arcLength} quests - one quest per dungeon.");
        sb.AppendLine();

        // ---- Castle variant catalog (CastleCatalog.All: id + display name + tone) ----
        sb.AppendLine(
            "Castle variants - the FIRST action of the arc picks ONE via the reserved flag:");
        foreach (CastleVariant variant in CastleCatalog.All)
        {
            sb.AppendLine($"- {variant.Id} - {variant.DisplayName}: {variant.Tone}");
        }
        sb.AppendLine();

        // ---- Themes + per-theme boss/item pools (ThemeCatalog.V1 x BossCatalog.ForTheme) ----
        ThemeDef starter = ThemeCatalog.V1[0]; // §15.7: the first v1 theme is the starter theme
        sb.AppendLine(
            $"Dungeon themes and pools - quest 1 covers the starter theme \"{starter.Id}\"; "
            + "later quests may use any theme; the FINAL quest's boss comes from the final theme's pool:");
        foreach (ThemeDef theme in ThemeCatalog.V1)
        {
            string bosses = string.Join(
                ", ", BossCatalog.ForTheme(theme.Id).Select(b => $"{b.Id} ({b.Name})"));
            sb.AppendLine(
                $"- {theme.Id} - {theme.DisplayName} ({theme.ElementalHook.Replace('_', ' ')})");
            sb.AppendLine($"  boss pool: {bosses}");
            sb.AppendLine($"  item pool: {string.Join(", ", theme.ItemPool)}");
        }
        sb.AppendLine();

        // ---- Reply contract (literal prose; §11.3/§13.3 schema, Chronicler subset) ----
        sb.AppendLine(
            "Reply ONLY as a JSON array of actions - no prose, no markdown, no code fences.");
        sb.AppendLine("You may use ONLY these action types:");
        sb.AppendLine(
            "  set_flag: {\"type\":\"set_flag\",\"flag\":\"snake_case\",\"value\":true}");
        sb.AppendLine(
            "  add_quest: {\"type\":\"add_quest\",\"quest\":{\"title\":\"...\","
            + "\"description\":\"...\",\"dungeon\":\"<id|new>\",");
        sb.AppendLine(
            "             \"new_dungeon\":{\"theme_id\":\"...\",\"floors\":1},"
            + "\"flags\":[{\"name\":\"...\",\"purpose\":\"chest|door|teleport|monster\","
            + "\"detail\":\"...\"}],");
        sb.AppendLine(
            "             \"reward\":{\"gold\":N,\"items\":[{\"item_id\":\"...\","
            + "\"qty\":N}]},\"boss_id\":\"<id|null>\"}}");
        sb.AppendLine(
            "  create_dungeon: {\"type\":\"create_dungeon\",\"theme_id\":\"...\","
            + "\"floors\":1,\"name\":\"...\"}");
        sb.AppendLine();
        sb.AppendLine("Action notes:");
        sb.AppendLine(
            "- set_flag: the reserved flag \"castle_variant\" is the arc's FIRST action - "
            + "its value is a castle variant id (string) from the list above. Other "
            + "free-form snake_case flags are lore flags (value true).");
        sb.AppendLine(
            "- add_quest: the \"new_dungeon\" block is required when and only when "
            + "\"dungeon\" is \"new\" (the quest then creates its own dungeon); "
            + "\"dungeon\" may instead reference an existing dungeon id. The engine "
            + "sets each quest's giver, kind, status and visibility - you author "
            + "title, description, dungeon, flags, reward and boss_id.");
        sb.AppendLine(
            "- create_dungeon: declares a dungeon outside any quest (the engine "
            + "assigns its id and level); story quests usually inline their dungeon "
            + "via new_dungeon instead.");
        sb.AppendLine();

        // ---- Rules (literal prose; ids/floors/flags/boss-curve per the card) ----
        sb.AppendLine("Rules:");
        sb.AppendLine(
            "- Use ONLY ids from the lists above (castle variants, theme ids, boss ids, "
            + "item ids); never invent themes, castles, bosses or items.");
        sb.AppendLine("- Every dungeon has 1-4 floors (\"floors\").");
        sb.AppendLine(
            "- Every quest declares 1-4 flags; each flag's \"purpose\" is one of: "
            + "chest, door, teleport, monster.");
        sb.AppendLine(
            "- The final quest's \"boss_id\" must be a boss id from the FINAL quest's "
            + "theme pool - pick the final theme first, then the boss from its pool "
            + "(theme aligned to the boss). Every earlier quest carries "
            + "\"boss_id\": null.");
        sb.AppendLine(
            "- The engine computes each dungeon's level from the story curve (story "
            + "dungeon k, 0-based: level = clamp(3 + 6*k, 3, 100)) - scale reward "
            + "gold to that level (0-2000); never assign levels yourself.");
        sb.AppendLine(
            "- Quest descriptions: 1-2 sentences. Each quest follows the previous "
            + "one by narrative consequence; quest 1 fits the chosen castle "
            + "variant and the premise.");

        return sb.ToString();
    }

    /// <summary>
    /// The Chronicler <see cref="NpcProfile"/> (the Maren registration
    /// pattern): persona = the system prompt from <see cref="Build"/>,
    /// canned fallback lines = short in-persona lines served when no model
    /// is available (T6.3 then falls back to the stub arc).
    /// </summary>
    internal static NpcProfile ChroniclerProfile(string premise, int arcLength) => new(
        "chronicler",
        Build(premise, arcLength),
        [
            "The Chronicler studies the blank first page, quill hovering.",
            "*Ink pools in the candlelight. The Chronicler begins the tale in a low voice.*",
        ]);
}
