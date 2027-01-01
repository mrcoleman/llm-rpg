using System.Text;
using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Story;

// Pure quest lifecycle ops: inputs never mutated, no file IO, no RNG.
// Caller resolves the dungeon first, so quest.Dungeon is a known id in AddQuest.
// Birth states (caller's Status/Visible overwritten): story = visible+active, side = visible+hidden ("posted").

/// <summary>Pure quest lifecycle operations over (arc, world, inventory).</summary>
public static class QuestOps
{
    /// <summary>Castle Ruler npc id — giver of every story quest.</summary>
    public const string RulerGiverId = "castle_ruler";

    /// <summary>Dungeon-id shape carrying the theme: <c>dg_&lt;theme&gt;_&lt;NN&gt;</c>.</summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_\d{2}$", RegexOptions.Compiled);

    /// <summary>Assigns engine-owned id <c>q_{slug(title)}</c> with lowest free numeric suffix on collision.</summary>
    public static string AssignQuestId(StoryArcFile arc, string title)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(title);

        var taken = new HashSet<string>(arc.Quests.Select(q => q.Id), StringComparer.Ordinal);

        string baseId = $"q_{Slug(title)}";
        string candidate = baseId;
        int suffix = 2;
        while (!taken.Add(candidate))
        {
            candidate = $"{baseId}_{suffix++}";
        }

        return candidate;
    }

    /// <summary>Validates and appends the quest to the arc plus its live <see cref="QuestEntry"/> echo to the world, applying the birth state.</summary>
    /// <remarks>Known-dungeon check runs last so malformed ids report their shape; each failure names the field. Caller must resolve the dungeon first.</remarks>
    public static (StoryArcFile Arc, WorldState World) AddQuest(StoryArcFile arc, WorldState world, Quest quest)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(quest);

        ValidateQuest(quest, arc, world);

        bool isStory = quest.Kind == "story";
        Quest born = quest with
        {
            Status = isStory ? "active" : "hidden",
            Visible = true,
        };
        QuestEntry echo = new(born.Id, born.Status, born.Visible, born.Dungeon);

        StoryArcFile newArc = arc with { Quests = [.. arc.Quests, born] };
        WorldState newWorld = world with { Quests = [.. world.Quests, echo] };
        return (newArc, newWorld);
    }

    /// <summary>Accepts a posted side quest: visible+hidden → active. Story quests are auto-offered, so an active entry throws.</summary>
    /// <remarks>Entries carry no Kind; visible+hidden is exclusively the posted side-quest state.</remarks>
    /// <exception cref="KeyNotFoundException">Unknown quest id.</exception>
    /// <exception cref="InvalidOperationException">Quest cannot be accepted.</exception>
    public static WorldState AcceptQuest(WorldState world, string questId)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(questId);

        QuestEntry entry = world.Quests.FirstOrDefault(q => q.Id == questId)
            ?? throw new KeyNotFoundException(
                $"Unknown quest id \"{questId}\" — world.json holds no entry for it.");

        if (entry.Visible && entry.Status == "hidden")
        {
            var accepted = new List<QuestEntry>(world.Quests.Count);
            foreach (QuestEntry row in world.Quests)
            {
                accepted.Add(row.Id == questId ? row with { Status = "active" } : row);
            }

            return world with { Quests = accepted };
        }

        if (entry.Visible && entry.Status == "active")
        {
            throw new InvalidOperationException(
                $"Quest \"{questId}\" cannot be accepted — story quests are auto-offered (D1); "
                + $"the quest is already active and AcceptQuest only accepts posted (visible+hidden) side quests.");
        }

        throw new InvalidOperationException(
            $"Quest \"{questId}\" cannot be accepted — visible={entry.Visible}, status \"{entry.Status}\"; "
            + "only a posted (visible+hidden) side quest can be accepted (D1).");
    }

    /// <summary>Promotes visible hidden/active quests whose arc-declared flags are all fired to <c>ready_to_turn_in</c>; entries without an arc counterpart are unchanged.</summary>
    public static WorldState EvaluateQuests(StoryArcFile arc, WorldState world)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(world);

        var questsById = new Dictionary<string, Quest>(StringComparer.Ordinal);
        foreach (Quest quest in arc.Quests)
        {
            questsById[quest.Id] = quest;
        }

        var evaluated = new List<QuestEntry>(world.Quests.Count);
        foreach (QuestEntry entry in world.Quests)
        {
            bool promotes = entry.Visible
                && (entry.Status == "hidden" || entry.Status == "active")
                && questsById.TryGetValue(entry.Id, out Quest? quest)
                && quest is not null
                && quest.Flags.All(flag => world.Flags.Contains(flag.Name));

            evaluated.Add(promotes ? entry with { Status = "ready_to_turn_in" } : entry);
        }

        return world with { Quests = evaluated };
    }

    /// <summary>Completes a quest, grants its reward, and unlocks the next story quest (visible+active). Side/final turn-ins unlock nothing.</summary>
    /// <remarks>Requires a visible <c>ready_to_turn_in</c> entry, or an active entry with all arc flags fired. Successor is the next story quest in arc order (no chain-link field). Reward grant is all-or-nothing.</remarks>
    /// <exception cref="KeyNotFoundException">Unknown quest id.</exception>
    /// <exception cref="InvalidOperationException">Not turnable: hidden/invisible, flags not fired, already completed, or arc/world out of sync.</exception>
    public static (WorldState World, InventoryFile Inv) TurnIn(StoryArcFile arc, WorldState world, InventoryFile inv, string questId)
    {
        ArgumentNullException.ThrowIfNull(arc);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(inv);
        ArgumentNullException.ThrowIfNull(questId);

        QuestEntry entry = world.Quests.FirstOrDefault(q => q.Id == questId)
            ?? throw new KeyNotFoundException(
                $"Unknown quest id \"{questId}\" — world.json holds no entry for it.");

        Quest quest = arc.Quests.FirstOrDefault(q => q.Id == questId)
            ?? throw new InvalidOperationException(
                $"Quest \"{questId}\" has a world entry but no arc content — the arc and world are out of sync "
                + "(D5: every echo appends alongside its quest).");

        if (!entry.Visible || entry.Status == "hidden")
        {
            throw new InvalidOperationException(
                $"Quest \"{questId}\" cannot be turned in — visible={entry.Visible}, status \"{entry.Status}\"; "
                + "only a visible ready_to_turn_in quest (or an active quest with ALL flags fired — §13.2) can be turned in.");
        }

        if (entry.Status == "completed")
        {
            throw new InvalidOperationException(
                $"Quest \"{questId}\" is already completed — turning it in again would double-grant the reward.");
        }

        // ready_to_turn_in, or active with every declared flag fired.
        if (entry.Status != "ready_to_turn_in"
            && !(entry.Status == "active" && quest.Flags.All(f => world.Flags.Contains(f.Name))))
        {
            IReadOnlyList<string> missing = [.. quest.Flags.Where(f => !world.Flags.Contains(f.Name)).Select(f => f.Name)];
            string missingDetail = missing.Count > 0
                ? $" (missing: {string.Join(", ", missing.Select(m => $"\"{m}\""))})"
                : string.Empty;
            throw new InvalidOperationException(
                $"Quest \"{questId}\" cannot be turned in — status \"{entry.Status}\" with flags NOT all fired"
                + missingDetail
                + "; turn-in requires ready_to_turn_in or active with every declared flag in world.Flags (§13.2).");
        }

        Quest? successor = FindStorySuccessor(arc, quest);
        if (successor is not null && !world.Quests.Any(q => q.Id == successor.Id))
        {
            throw new InvalidOperationException(
                $"Story successor \"{successor.Id}\" has no world entry — the arc and world are out of sync (D5).");
        }

        // ApplyRewards validates before building, so a bad reward throws with inputs untouched.
        InventoryFile rewarded = InventoryOps.ApplyRewards(inv, quest.Reward.Gold, 0, quest.Reward.Items);

        var quests = new List<QuestEntry>(world.Quests.Count);
        foreach (QuestEntry row in world.Quests)
        {
            if (row.Id == questId)
            {
                // Completed stays visible (journal dims it, does not hide it).
                quests.Add(row with { Status = "completed" });
            }
            else if (successor is not null && row.Id == successor.Id)
            {
                quests.Add(row with { Visible = true, Status = "active" });
            }
            else
            {
                quests.Add(row);
            }
        }

        return (world with { Quests = quests }, rewarded);
    }

    /// <summary>Fires a flag (snake_case, not reserved). Declared names are quest flags; undeclared valid names are lore flags. Idempotent.</summary>
    public static WorldState SetFlag(WorldState world, string name)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(name);

        if (!FlagRegistry.IsValidName(name))
        {
            throw new ArgumentException(
                $"Flag name \"{name}\" violates the snake_case rule (D4/§13.7: ^[a-z0-9]+(_[a-z0-9]+)*$).",
                nameof(name));
        }

        if (FlagRegistry.IsReserved(name))
        {
            throw new ArgumentException(
                $"Flag name \"{name}\" is reserved (§6.2 — Chronicler mode only; D4 rejects it everywhere else).",
                nameof(name));
        }

        var flags = new List<string>(world.Flags);
        if (!flags.Contains(name))
        {
            flags.Add(name);
        }

        return world with { Flags = flags };
    }

    /// <summary>Next story quest after <paramref name="completed"/> in arc order; null for side quests or the final story quest.</summary>
    private static Quest? FindStorySuccessor(StoryArcFile arc, Quest completed)
    {
        if (completed.Kind != "story")
        {
            return null;
        }

        bool pastCompleted = false;
        foreach (Quest candidate in arc.Quests)
        {
            if (pastCompleted)
            {
                if (candidate.Kind == "story")
                {
                    return candidate;
                }
            }
            else if (candidate.Id == completed.Id)
            {
                pastCompleted = true;
            }
        }

        return null;
    }

    /// <summary>Journal filter: visible rows, in world order.</summary>
    public static IReadOnlyList<QuestEntry> VisibleQuests(WorldState world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return [.. world.Quests.Where(q => q.Visible)];
    }

    /// <summary>
    /// Travelable if the index entry is <c>"accessible"</c>, no referencing quest is invisible, and no referencing quest is posted (visible+hidden) unless another reference is already unlocked. The escape keeps a posted side quest on an already-unlocked dungeon from locking it. Unknown ids return false.
    /// </summary>
    public static bool IsTravelable(WorldState world, string dungeonId)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(dungeonId);

        DungeonIndexEntry? indexEntry = world.Dungeons.FirstOrDefault(d => d.Id == dungeonId);
        if (indexEntry is null || indexEntry.Status != "accessible")
        {
            return false;
        }

        bool postedLock = false;
        bool unlockedReference = false;
        foreach (QuestEntry quest in world.Quests)
        {
            if (quest.Dungeon != dungeonId)
            {
                continue;
            }

            if (!quest.Visible)
            {
                return false;
            }

            if (quest.Status == "hidden")
            {
                postedLock = true;
            }
            else
            {
                unlockedReference = true;
            }
        }

        return !postedLock || unlockedReference;
    }

    /// <summary>Full quest validation; each failure throws naming the field. Flag rules come from <see cref="FlagRegistry"/>.</summary>
    private static void ValidateQuest(Quest quest, StoryArcFile arc, WorldState world)
    {
        if (quest.Kind != "story" && quest.Kind != "side")
        {
            throw new ArgumentException(
                $"Quest kind \"{quest.Kind}\" is invalid — the kind must be \"story\" or \"side\" (§11.1).",
                "quest.Kind");
        }

        if (quest.Kind == "story")
        {
            if (quest.Giver != RulerGiverId)
            {
                throw new ArgumentException(
                    $"Story quests are given by the castle Ruler only (§6.1/§7.1) — quest.Giver must be \"{RulerGiverId}\", got \"{quest.Giver}\".",
                    "quest.Giver");
            }
        }
        else if (quest.Giver.Length == 0 || !FlagRegistry.IsValidName(quest.Giver))
        {
            throw new ArgumentException(
                $"Side quest giver \"{quest.Giver}\" is invalid — it must be a non-empty snake_case npc id (the M3 roster, assets/npcs.json).",
                "quest.Giver");
        }

        if (quest.Description.Length == 0)
        {
            throw new ArgumentException(
                "Quest description must not be empty (§11.1 — description is REQUIRED, 1–2 sentences).",
                "quest.Description");
        }

        if (quest.Floors is < 1 or > 4)
        {
            throw new ArgumentOutOfRangeException(
                "quest.Floors",
                $"Quest floors must be 1–4 (§13.2), got {quest.Floors}.");
        }

        if (quest.Flags.Count is < 1 or > 4)
        {
            throw new ArgumentException(
                $"A quest declares 1–4 flags (§11.1/A.6), got {quest.Flags.Count}.",
                "quest.Flags");
        }

        foreach (FlagDecl flag in quest.Flags)
        {
            if (!FlagRegistry.IsValidName(flag.Name))
            {
                throw new ArgumentException(
                    $"Flag name \"{flag.Name}\" violates the snake_case rule (D4/§13.7: ^[a-z0-9]+(_[a-z0-9]+)*$).",
                    "quest.Flags");
            }

            if (FlagRegistry.IsReserved(flag.Name))
            {
                throw new ArgumentException(
                    $"Flag name \"{flag.Name}\" is reserved (§6.2 — Chronicler mode only; D4).",
                    "quest.Flags");
            }
        }

        // Campaign-wide uniqueness: one firing must never tick two checklists.
        IReadOnlyList<string> duplicates = FlagRegistry.DuplicateNames(arc, [.. quest.Flags.Select(f => f.Name)]);
        if (duplicates.Count > 0)
        {
            throw new ArgumentException(
                $"Flag name(s) {string.Join(", ", duplicates.Select(d => $"\"{d}\""))} collide campaign-wide — "
                + "repeated within the quest or already declared by another quest (D4: one firing must never tick two checklists).",
                "quest.Flags");
        }

        Match dungeonMatch = DungeonIdPattern.Match(quest.Dungeon);
        if (!dungeonMatch.Success)
        {
            throw new ArgumentException(
                $"The quest dungeon id \"{quest.Dungeon}\" does not match the dg_<theme>_<NN> shape "
                + "(^dg_(\\w+)_\\d{2}$) — the theme lives in the dungeon-id prefix (CampaignFactory's contract).",
                "quest.Dungeon");
        }

        string themeId = dungeonMatch.Groups[1].Value;
        if (!ThemeCatalog.V1.Any(t => t.Id == themeId))
        {
            throw new ArgumentException(
                $"Unknown theme \"{themeId}\" in dungeon id \"{quest.Dungeon}\" (§15.7 — themes come from ThemeCatalog).",
                "quest.Dungeon");
        }

        foreach (InventoryItem item in quest.Reward.Items)
        {
            if (!ItemCatalog.All.Any(i => i.Id == item.ItemId))
            {
                throw new ArgumentException(
                    $"Reward item \"{item.ItemId}\" is not in the item catalog (§15.2 — D7: M4 validates membership only).",
                    "quest.Reward.Items");
            }
        }

        if (quest.Reward.Gold < 0)
        {
            throw new ArgumentOutOfRangeException(
                "quest.Reward.Gold",
                $"Quest reward gold must be non-negative (§11.1; D7 — M4 validates non-negative only), got {quest.Reward.Gold}.");
        }

        if (arc.Quests.Any(q => q.Id == quest.Id))
        {
            throw new ArgumentException(
                $"Quest id \"{quest.Id}\" already exists in the arc (D3 — ids are engine-assigned via AssignQuestId and unique).",
                "quest.Id");
        }

        if (!world.Dungeons.Any(d => d.Id == quest.Dungeon))
        {
            throw new ArgumentException(
                $"Unknown dungeon id \"{quest.Dungeon}\" — not in the world index; resolve the dungeon FIRST "
                + "(inline: QuestDungeons.CreateForQuest + index append — the AddQuest ordering contract).",
                "quest.Dungeon");
        }
    }

    /// <summary>Title → slug, mirroring <see cref="StubArcGenerator"/>'s rule: lowercase, non-alphanumerics → '_', runs collapsed, edge '_' trimmed.</summary>
    private static string Slug(string title)
    {
        var slug = new StringBuilder(title.Length + 4);
        foreach (char c in title.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '_')
            {
                slug.Append('_');
            }
        }

        while (slug.Length > 0 && slug[^1] == '_')
        {
            slug.Length--;
        }

        return slug.ToString();
    }
}