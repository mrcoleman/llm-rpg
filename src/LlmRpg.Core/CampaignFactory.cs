using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core;

/// <summary>
/// Creation inputs for <see cref="CampaignFactory.Create"/>. Defaults:
/// <c>Seed</c> null → <see cref="Environment.TickCount"/> (a provided negative
/// seed is rejected), <c>Repo</c> null → the XDG-default repository,
/// <c>Arc</c> null → <see cref="StubArcGenerator"/>, <c>Language</c> null or
/// unknown → English.
/// </summary>
public record CampaignOptions(
    string Name,
    string? Premise,
    long? Seed,
    SaveRepository? Repo,
    IArcGenerator? Arc,
    string? ThemePackId = null,
    CampaignScript? Script = null,
    StoryArcFile? ArcFile = null,
    string? Language = null);

/// <summary>Outcome of <see cref="CampaignFactory.Create"/>.</summary>
/// <param name="DungeonIds">Story dungeon ids in arc order; side-quest dungeons (seeded after the story loop) are not listed.</param>
public record CampaignSummary(
    string Id,
    CampaignMeta Meta,
    StoryArcFile Arc,
    IReadOnlyList<string> DungeonIds);

/// <summary>
/// End-to-end, deterministic campaign creator: generates the arc, carves and
/// quest-binds every story dungeon, writes the save files, and only then
/// points <c>campaigns/current</c> at the new campaign (so a failed creation
/// never leaves the pointer on a half-written campaign).
/// </summary>
/// <remarks>
/// <see cref="Quest"/> carries no ThemeId — the theme is parsed from the
/// dungeon id (<c>dg_&lt;theme&gt;_&lt;NN&gt;</c>), so custom arc generators
/// must produce ids in that shape.
/// </remarks>
public sealed class CampaignFactory
{
    /// <summary>
    /// The dungeon-id shape that carries the theme id (Quest has no ThemeId):
    /// <c>dg_&lt;theme&gt;_&lt;NN&gt;</c> — "dg_crypt_01" → "crypt".
    /// </summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_\d{2}$", RegexOptions.Compiled);

    /// <summary>Creates a complete campaign, deterministic given <paramref name="opts"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><c>opts.Seed</c> was provided and negative.</exception>
    /// <exception cref="ArgumentException">A quest dungeon id does not match <c>^dg_(\w+)_\d{2}$</c>.</exception>
    /// <exception cref="KeyNotFoundException">A dungeon id parses but names an unknown theme.</exception>
    public CampaignSummary Create(CampaignOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);

        // Reject a negative provided seed before any IO; the TickCount fallback is used as-is.
        long seed;
        if (opts.Seed is long provided)
        {
            if (provided < 0)
            {
                throw new ArgumentOutOfRangeException("opts.Seed",
                    $"The campaign seed must be non-negative, got {provided}.");
            }

            seed = provided;
        }
        else
        {
            seed = Environment.TickCount; // int → long
        }

        string campaignId = $"campaign_{seed:x8}";

        SaveRepository repo = opts.Repo ?? new SaveRepository();

        // A matching registry override wins over the store lookup.
        ThemePack currentPack = ThemePackRegistry.Current;
        ThemePack pack = opts.ThemePackId is null
            || string.Equals(opts.ThemePackId, currentPack.Id, StringComparison.Ordinal)
                ? currentPack
                : ThemePackStore.Default(repo.Root).Load(opts.ThemePackId);
        using IDisposable packScope = ThemePackRegistry.Use(pack);

        // An explicit ArcFile wins, else the injected generator or the stub.
        IArcGenerator arcGenerator = opts.Arc ?? new StubArcGenerator();
        StoryArcFile arc = opts.ArcFile ?? arcGenerator.Generate(new ArcRequest(opts.Name, seed, opts.Premise));
        CampaignMeta meta = new(
            opts.Name, opts.Premise, arc.CastleVariant,
            Day: 1, Phase: "town", StoryStep: 0, Status: "active", Seed: seed,
            ThemePack: pack.Id,
            Language: CampaignLanguages.Normalize(opts.Language));

        repo.EnsureCampaignDir(campaignId);
        repo.WriteCampaignMeta(campaignId, meta);

        repo.WriteParty(campaignId, StartingRoster.Generate(seed));
        repo.WriteInventory(campaignId, new InventoryFile(Gold: 100, AmberShards: 0, Items: []));

        var dungeonIds = new List<string>(arc.Quests.Count);
        var dungeonIndex = new List<DungeonIndexEntry>(arc.Quests.Count);
        // Kept for the side-quest seeding below, which re-binds onto quest 1's file.
        var boundDungeons = new List<DungeonFile>(arc.Quests.Count);
        for (int k = 0; k < arc.Quests.Count; k++)
        {
            Quest quest = arc.Quests[k];
            string themeId = ParseThemeId(quest.Dungeon);

            DungeonRequest request = new(
                Id: quest.Dungeon,
                ThemeId: themeId,
                Floors: quest.Floors,
                Level: LevelScaling.StoryLevel(k),
                Seed: SeededRng.Mix(seed, 1000 + k),
                CreatedDay: 1);

            DungeonFile dungeon = DungeonGenerator.Generate(request);
            DungeonFile bound = QuestBinder.BindQuest(
                dungeon, quest, new SeededRng(SeededRng.Mix(seed, 2000 + k)));
            repo.WriteDungeon(campaignId, quest.Dungeon, bound);

            boundDungeons.Add(bound);
            dungeonIds.Add(quest.Dungeon);
            dungeonIndex.Add(new DungeonIndexEntry(
                bound.Id, themeId, bound.Floors.Count, bound.Level, bound.Status));
        }

        // Two paths share the carving above: without a Script, pack side
        // quests seed into the arc/world; with one, side quests live in
        // story/script.json with their own state machines.
        WorldState world;
        CampaignScript? generatedScript = opts.Script;

        if (generatedScript is null)
        {
            world = new WorldState(
                Flags: [],
                Quests: [.. arc.Quests.Select(q => new QuestEntry(q.Id, q.Status, q.Visible, q.Dungeon))],
                Dungeons: dungeonIndex);

            foreach (SideQuestDef def in SideQuestCatalog.All)
            {
                string questId = QuestOps.AssignQuestId(arc, def.Title);
                string dungeonId;
                Quest probe;
                if (def.Dungeon is SideQuestDungeonTarget.InlineDungeon inline)
                {
                    probe = new Quest(
                        Id: questId, Title: def.Title, Description: def.Description,
                        Kind: "side", Giver: def.Giver, Dungeon: inline.ThemeId,
                        Flags: def.Flags, Reward: def.Reward, BossId: null,
                        Status: "hidden", Visible: true, Floors: inline.Floors);

                    QuestDungeonResult created =
                        QuestDungeons.CreateForQuest(probe, 1, seed, world, arc);
                    repo.WriteDungeon(campaignId, created.DungeonId, created.Bound);
                    dungeonId = created.DungeonId;
                    world = world with
                    {
                        Dungeons = [.. world.Dungeons, created.NewIndexEntry!],
                    };
                }
                else
                {
                    if (arc.Quests.Count == 0)
                    {
                        throw new ArgumentException(
                            "The campaign arc holds no quests — the SideQuestCatalog's ExistingQuest1 def "
                            + "(barkeep) targets quest 1's dungeon and cannot resolve; a custom "
                            + "IArcGenerator implementation must produce at least one quest.",
                            "opts.Arc");
                    }

                    Quest first = arc.Quests[0];
                    DungeonFile boundFirst = boundDungeons[0];
                    probe = new Quest(
                        Id: questId, Title: def.Title, Description: def.Description,
                        Kind: "side", Giver: def.Giver, Dungeon: first.Dungeon,
                        Flags: def.Flags, Reward: def.Reward, BossId: null,
                        Status: "hidden", Visible: true, Floors: boundFirst.Floors.Count);

                    DungeonFile rebound = QuestDungeons.BindExisting(
                        boundFirst, probe, seed, world.Dungeons.Count);
                    repo.WriteDungeon(campaignId, first.Dungeon, rebound);
                    dungeonId = first.Dungeon;
                }

                Quest quest = probe with { Dungeon = dungeonId };
                (arc, world) = QuestOps.AddQuest(arc, world, quest);
            }

            repo.WriteWorld(campaignId, world);
            repo.WriteArc(campaignId, arc);
            repo.SetCurrentCampaign(campaignId);
            return new CampaignSummary(campaignId, meta, arc, dungeonIds);
        }

        // Carve each unassigned side-quest dungeon and persist concrete ids.
        var resolvedSideQuests = new List<SideQuestScript>(generatedScript.SideQuests.Count);
        world = new WorldState(
            Flags: [],
            Quests: [.. arc.Quests.Select(q => new QuestEntry(q.Id, q.Status, q.Visible, q.Dungeon))],
            Dungeons: dungeonIndex);

        foreach (SideQuestScript side in generatedScript.SideQuests)
        {
            var resolvedDungeons = new List<SideQuestDungeon>(side.Dungeons.Count);
            foreach (SideQuestDungeon dungeonDef in side.Dungeons)
            {
                if (!string.IsNullOrEmpty(dungeonDef.DungeonId))
                {
                    resolvedDungeons.Add(dungeonDef);
                    continue;
                }

                Quest probe = new(
                    Id: side.Id,
                    Title: side.Title,
                    Description: side.Description,
                    Kind: "side",
                    Giver: side.Giver,
                    Dungeon: dungeonDef.ThemeId,
                    Flags: dungeonDef.Flags,
                    Reward: side.Reward,
                    BossId: null,
                    Status: "hidden",
                    Visible: false,
                    Floors: dungeonDef.Floors);

                QuestDungeonResult created =
                    QuestDungeons.CreateForQuest(probe, 1, seed, world, arc);
                repo.WriteDungeon(campaignId, created.DungeonId, created.Bound);
                // Lock gate lives in the index, not the quest entry (entries
                // are seeded with an empty Dungeon ref); ScriptOps flips the
                // entry to "accessible" when its stage starts.
                world = world with
                {
                    Dungeons = [.. world.Dungeons, created.NewIndexEntry! with { Status = "locked" }],
                };
                resolvedDungeons.Add(dungeonDef with { DungeonId = created.DungeonId });
            }

            resolvedSideQuests.Add(side with { Dungeons = resolvedDungeons });
        }

        generatedScript = generatedScript with { SideQuests = resolvedSideQuests };

        var worldQuests = world.Quests.ToList();
        foreach (SideQuestScript side in generatedScript.SideQuests)
        {
            worldQuests.Add(new QuestEntry(side.Id, "hidden", false, "", side.InitialState));
        }

        string initialMainState = generatedScript.States.Count > 0 ? generatedScript.States[0].Id : "";
        ScriptState? initialState = generatedScript.States.FirstOrDefault(s => s.Id == initialMainState);
        if (initialState is not null && !string.IsNullOrEmpty(initialState.QuestId))
        {
            int qi = worldQuests.FindIndex(q => q.Id == initialState.QuestId);
            if (qi >= 0)
            {
                worldQuests[qi] = worldQuests[qi] with { Status = "active", Visible = true };
            }
        }

        world = world with { Quests = worldQuests, CurrentState = initialMainState };

        repo.WriteScript(campaignId, generatedScript);
        repo.WriteWorld(campaignId, world);

        repo.WriteArc(campaignId, arc);
        repo.SetCurrentCampaign(campaignId);

        return new CampaignSummary(campaignId, meta, arc, dungeonIds);
    }

    /// <summary>Theme id from a <c>dg_&lt;theme&gt;_&lt;NN&gt;</c> dungeon id (Quest has no ThemeId).</summary>
    /// <exception cref="ArgumentException">The id is null/empty or does not match that shape.</exception>
    private static string ParseThemeId(string dungeonId)
    {
        if (!string.IsNullOrEmpty(dungeonId))
        {
            Match match = DungeonIdPattern.Match(dungeonId);
            if (match.Success)
            {
                return match.Groups[1].Value;
            }
        }

        throw new ArgumentException(
            $"The quest dungeon id \"{dungeonId}\" does not match the dg_<theme>_<NN> shape "
            + "(^dg_(\\w+)_\\d{2}$) — Quest carries no ThemeId, so the theme lives in the "
            + "dungeon-id prefix; custom IArcGenerator implementations MUST produce ids in "
            + "this shape.",
            "quest.Dungeon");
    }
}
