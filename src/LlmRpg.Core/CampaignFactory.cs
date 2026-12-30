using System.Text.RegularExpressions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Rng;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core;

// CampaignFactory (POC 1 T4.3, spec §6.2 / §5.2 / Appendix A.5): the
// end-to-end campaign creation — the §6.2 arc steps executed in one seeded
// pass: the story arc, the starting roster and inventory, ALL story dungeons
// carved AND quest-bound at creation time (§6.2: "all story dungeons carved
// immediately at campaign creation (seeded) and saved"; the per-quest seeds
// derive from the campaign seed + quest index — reproducible retries), the
// full A.5 save layout written atomically through the SaveRepository, and the
// current-campaign pointer set LAST.
//
// SEED HANDLING (orchestrator clarification 2): seed = opts.Seed ??
// Environment.TickCount (cast to long). A PROVIDED negative seed throws
// ArgumentOutOfRangeException — the campaign id stays clean/hex-safe; the
// TickCount fallback is used as-is (it can wrap negative on long-lived hosts —
// the id then grows past 8 hex digits, still deterministic and hex-safe).
// campaignId = $"campaign_{seed:x8}" (design decision D4: deterministic given
// the seed — 8 hex digits for seeds < 2^32, longer for bigger seeds).
//
// THEME DERIVATION (orchestrator clarification 3): Quest carries NO ThemeId
// member (T4.1) — the theme is encoded in the dungeon-id prefix: quest.Dungeon
// must match ^dg_(\w+)_\d{2}$ ("dg_crypt_01" → "crypt"); an unparseable id
// throws ArgumentException. The contract: stub arcs always produce parseable
// ids; custom injected arcs MUST too. An id that parses but names an unknown
// theme propagates ThemeCatalog.ById's KeyNotFoundException from the
// generator (the documented failure mode).
//
// REPO DEFAULT (orchestrator clarification 4): opts.Repo ?? new
// SaveRepository() (the XDG default per D8 — the Poc1 harness injects a temp
// root in T5.2; tests always inject temp roots). Write order:
// EnsureCampaignDir FIRST, then campaign.json / party.json / inventory.json /
// the per-quest dungeon files / world.json / story/arc.json, and SetCurrent-
// Campaign LAST — the pointer only flips once the whole campaign is on disk.
//
// ARC DEFAULT (orchestrator clarification 5): opts.Arc ?? new
// StubArcGenerator(); the request is (opts.Name, seed, opts.Premise) and the
// arc's castle variant flows into the meta.
//
// PER-QUEST LOOP (orchestrator clarification 6 — deterministic order,
// k = 0..Quests.Count-1): DungeonRequest(Id = quest.Dungeon, ThemeId = the
// parsed theme, Floors = quest.Floors, Level = LevelScaling.StoryLevel(k),
// Seed = SeededRng.Mix(seed, 1000 + k), CreatedDay = 1; Name left null → the
// generator's seeded NameFragments pick) → DungeonGenerator.Generate →
// QuestBinder.BindQuest(dungeon, quest, new SeededRng(SeededRng.Mix(seed,
// 2000 + k))) → repo.WriteDungeon. The Mix indices keep the per-quest
// generation stream (1000 + k) and the binding stream (2000 + k) clear of the
// arc's own indices (0..length-1, length ≤ 8) and of the stub's 999
// arc-level stream.
//
// WORLD STATE (orchestrator clarification 7): flags empty; the quest entries
// echo the arc (id/status/visible/dungeon); the dungeon index carries the
// parsed theme, the generated floor count, the StoryLevel(k) level and the
// "accessible" status. Party: StartingRoster.Generate(seed); inventory: 100
// gold / 0 amber shards / no items (D6).
//
// SIDE-QUEST SEEDING (M4 T2.2 — D9): AFTER the story loop (same write
// discipline — the side dungeon files land before world.json/arc.json, the
// pointer stays last), the 3 SideQuestCatalog defs seed into EVERY campaign:
// per def — QuestOps.AssignQuestId (engine-owned id, D3; the pinned def ids
// match for the fixed titles) → resolve the dungeon FIRST (the AddQuest
// ordering contract — inline: QuestDungeons.CreateForQuest at level 1, the
// creation-time party average (§6.3/D6), + WriteDungeon + index append;
// existing: QuestDungeons.BindExisting onto quest 1's bound file + rewrite,
// the original placements preserved) → QuestOps.AddQuest (full validation —
// the catalog flag names sit outside the stub's pattern pool, so the D4
// campaign-wide uniqueness check passes at seeding, side-vs-story AND
// side-vs-side; D1 birth state: every def lands visible+hidden — "posted"
// on the giver's board). Seeds ride the D6 scheme: the index grows per
// inline def, so the carve/bind streams (3000+n / 4000+n) stay distinct per
// def and clear of every shipped stream (the ExistingQuest1 def's bind
// stream shares its index with the first inline def's — different target
// files, so no placement collision; the D6 discipline is staying clear of
// the shipped 1000+k / 2000+k / 999 / 0..len-1 streams, which holds).
// CampaignSummary.DungeonIds stays STORY-scoped (the story loop's output —
// the side dungeons seed after the loop and are not listed).

/// <summary>
/// The creation inputs of <see cref="CampaignFactory.Create"/>: the campaign
/// name and the optional premise (both carried into <c>campaign.json</c> and
/// the arc request), the optional campaign seed (null → <see
/// cref="Environment.TickCount"/>; a provided negative seed is rejected — see
/// <see cref="CampaignFactory.Create"/>), the save repository to write into
/// (null → the XDG-default <see cref="SaveRepository"/> per D8) and the
/// story-arc generator (null → <see cref="StubArcGenerator"/>).
/// </summary>
/// <param name="Name">The campaign name (<c>campaign.json</c> + the arc request).</param>
/// <param name="Premise">The optional premise (unused by the stub generator — preserved).</param>
/// <param name="Seed">The campaign seed; null → <see cref="Environment.TickCount"/>.</param>
/// <param name="Repo">The save repository; null → the XDG-default repository.</param>
/// <param name="Arc">The arc generator; null → <see cref="StubArcGenerator"/>.</param>
/// <param name="Language">
/// The generation language id (default null → English; unknown ids normalize
/// to English) persisted on <c>campaign.json</c>.
/// </param>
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

/// <summary>
/// The outcome of a successful <see cref="CampaignFactory.Create"/>: the
/// campaign id (<c>campaign_&lt;seed:x8&gt;</c>), the written campaign meta,
/// the full generated arc and the carved dungeon ids in arc order.
/// </summary>
/// <param name="Id">The campaign id.</param>
/// <param name="Meta">The campaign metadata written to <c>campaign.json</c>.</param>
/// <param name="Arc">The full arc written to <c>story/arc.json</c>.</param>
/// <param name="DungeonIds">
/// The STORY dungeon ids carved by the story loop, in arc order (M4 T2.2 —
/// the side-quest dungeons seed AFTER the loop per D9 and are not listed;
/// <see cref="Arc"/> carries the full arc, side quests included).
/// </param>
public record CampaignSummary(
    string Id,
    CampaignMeta Meta,
    StoryArcFile Arc,
    IReadOnlyList<string> DungeonIds);

/// <summary>
/// The end-to-end campaign creator (POC 1 T4.3, spec §6.2 / §5.2 / Appendix
/// A.5): resolves the seed and the campaign id (D4), generates the arc (the
/// injected <see cref="IArcGenerator"/> or the stub), writes the fresh-
/// campaign meta (Day 1, Phase "town", StoryStep 0, Status "active"), the
/// starting roster (T4.2) and the starting inventory (D6: 100 gold / 0 amber
/// shards / no items), carves AND quest-binds every story dungeon (§6.2 —
/// seeded per quest index, reproducible retries), seeds the 3
/// <see cref="SideQuestCatalog"/> side quests after the story loop (M4
/// T2.2 — D9: the barkeep def binds onto quest 1's existing dungeon; the
/// veteran_patron and inn_patron defs inline-create their dungeons at
/// level 1), writes the world state and the full arc, and points
/// <c>campaigns/current</c> at the new campaign
/// LAST. Deterministic given the options (spec Appendix A.1 rule 6).
/// </summary>
/// <remarks>
/// <para>
/// Write order (orchestrator clarification 4): <see
/// cref="SaveRepository.EnsureCampaignDir"/> first, then campaign.json /
/// party.json / inventory.json / the per-quest dungeon files / world.json /
/// story/arc.json, and <see cref="SaveRepository.SetCurrentCampaign"/> LAST —
/// a failed creation never leaves the pointer pointing at a half-written
/// campaign.
/// </para>
/// <para>
/// Theme contract (orchestrator clarification 3): <see cref="Quest"/> carries
/// no ThemeId — the theme is parsed from the quest's dungeon id (<c>dg_&lt;
/// theme&gt;_&lt;NN&gt;</c>); custom <see cref="IArcGenerator"/>
/// implementations MUST produce dungeon ids in this shape.
/// </para>
/// </remarks>
public sealed class CampaignFactory
{
    /// <summary>
    /// The dungeon-id shape that carries the theme id (Quest has no ThemeId):
    /// <c>dg_&lt;theme&gt;_&lt;NN&gt;</c> — "dg_crypt_01" → "crypt"
    /// (orchestrator clarification 3).
    /// </summary>
    private static readonly Regex DungeonIdPattern = new(@"^dg_(\w+)_\d{2}$", RegexOptions.Compiled);

    /// <summary>
    /// Creates a complete campaign: the arc, the roster, the inventory, every
    /// story dungeon (carved + quest-bound + saved), the world state and the
    /// full arc file — all written atomically through the repository, with
    /// <c>campaigns/current</c> pointing at the new campaign last.
    /// </summary>
    /// <remarks>
    /// Everything derives from the resolved seed (Appendix A.1 rule 6): the
    /// same options always produce the same campaign — identical campaign id,
    /// arc, roster and dungeon bytes (the §6.2 reproducible-retries contract).
    /// </remarks>
    /// <param name="opts">The creation options.</param>
    /// <returns>The campaign summary — id, meta, arc and dungeon ids.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="opts"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <c>opts.Seed</c> was provided and negative (the id stays clean/hex-
    /// safe; the TickCount fallback is never rejected).
    /// </exception>
    /// <exception cref="ArgumentException">
    /// A quest's dungeon id does not match <c>^dg_(\w+)_\d{2}$</c> — the theme
    /// lives in the dungeon-id prefix, so custom arcs must obey the shape.
    /// </exception>
    /// <exception cref="KeyNotFoundException">
    /// Propagated from <see cref="ThemeCatalog.ById"/> via <see
    /// cref="DungeonGenerator.Generate"/> on an id that parses but names an
    /// unknown theme.
    /// </exception>
    public CampaignSummary Create(CampaignOptions opts)
    {
        ArgumentNullException.ThrowIfNull(opts);

        // Seed resolution (orchestrator clarification 2): a provided negative
        // seed is rejected up front — before any IO — so the campaign id
        // stays clean/hex-safe; the TickCount fallback is used as-is (it can
        // wrap negative on long-lived hosts — the id then simply grows past 8
        // hex digits, still deterministic).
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

        // D4: deterministic given the seed — 8 hex digits for seeds < 2^32,
        // longer for bigger seeds.
        string campaignId = $"campaign_{seed:x8}";

        // The repository (orchestrator clarification 4): the skeleton first,
        // the pointer last.
        SaveRepository repo = opts.Repo ?? new SaveRepository();

        // Resolve the selected theme pack for the whole creation flow. A
        // matching registry override (e.g. tests with a temp user pack) wins
        // over the store lookup; otherwise load by id from the built-in +
        // save-root user themes store.
        ThemePack currentPack = ThemePackRegistry.Current;
        ThemePack pack = opts.ThemePackId is null
            || string.Equals(opts.ThemePackId, currentPack.Id, StringComparison.Ordinal)
                ? currentPack
                : ThemePackStore.Default(repo.Root).Load(opts.ThemePackId);
        using IDisposable packScope = ThemePackRegistry.Use(pack);

        // The arc: an explicit generated arc wins, else the injected
        // generator or the stub; the castle variant flows into meta.
        IArcGenerator arcGenerator = opts.Arc ?? new StubArcGenerator();
        StoryArcFile arc = opts.ArcFile ?? arcGenerator.Generate(new ArcRequest(opts.Name, seed, opts.Premise));
        CampaignMeta meta = new(
            opts.Name, opts.Premise, arc.CastleVariant,
            Day: 1, Phase: "town", StoryStep: 0, Status: "active", Seed: seed,
            ThemePack: pack.Id,
            Language: CampaignLanguages.Normalize(opts.Language));

        repo.EnsureCampaignDir(campaignId);
        repo.WriteCampaignMeta(campaignId, meta);

        // Party + inventory (orchestrator clarification 8; D6: the seeded
        // 8-recruit roster, 100 gold / 0 amber shards / no items).
        repo.WriteParty(campaignId, StartingRoster.Generate(seed));
        repo.WriteInventory(campaignId, new InventoryFile(Gold: 100, AmberShards: 0, Items: []));

        // The per-quest loop (orchestrator clarification 6 — deterministic
        // order): every story dungeon carved AND quest-bound at creation
        // (§6.2), saved under its quest's dungeon id.
        var dungeonIds = new List<string>(arc.Quests.Count);
        var dungeonIndex = new List<DungeonIndexEntry>(arc.Quests.Count);
        // The bound files (M4 T2.2): the barkeep side-quest def re-binds
        // onto quest 1's bound file — the seeding loop below reads it from
        // here (no re-read IO; QuestBinder.BindQuest is pure).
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
                CreatedDay: 1); // Name left null → the generator's seeded pick

            DungeonFile dungeon = DungeonGenerator.Generate(request);
            DungeonFile bound = QuestBinder.BindQuest(
                dungeon, quest, new SeededRng(SeededRng.Mix(seed, 2000 + k)));
            repo.WriteDungeon(campaignId, quest.Dungeon, bound);

            boundDungeons.Add(bound); // M4 T2.2 — the barkeep def's bind target
            dungeonIds.Add(quest.Dungeon);
            dungeonIndex.Add(new DungeonIndexEntry(
                bound.Id, themeId, bound.Floors.Count, bound.Level, bound.Status));
        }

        // Two creation paths share the story-dungeon carving above:
        //  - legacy/stub path (no Script supplied): the 3 pack side quests
        //    seed into the arc/world exactly as before (keeps existing
        //    deterministic tests and fixture campaigns intact);
        //  - generated-script path: arc holds story quests only; side quests
        //    live in story/script.json with their own state machines and
        //    one or more carved dungeons each.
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

        // Generated-script path: carve each side-quest dungeon (one or more
        // per quest), bind its declared flags/POIs, and assign concrete ids
        // into the persisted script.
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
                // Option-C lock rule: the side-quest dungeon is carved with
                // the index status "locked" — the quest gate lives in the
                // INDEX, not in the quest entry (seeded below with an empty
                // Dungeon reference, so QuestOps.IsTravelable's quest-
                // reference rules cannot lock it; any status != "accessible"
                // is non-travelable per IsTravelable). ScriptOps flips the
                // entry to "accessible" when the quest's state machine starts
                // or advances into the stage referencing this dungeon. The
                // pre-assigned-id continue path above never reaches here —
                // quest 1's dungeon (an ExistingQuest1 def's target) stays
                // "accessible".
                world = world with
                {
                    Dungeons = [.. world.Dungeons, created.NewIndexEntry! with { Status = "locked" }],
                };
                resolvedDungeons.Add(dungeonDef with { DungeonId = created.DungeonId });
            }

            resolvedSideQuests.Add(side with { Dungeons = resolvedDungeons });
        }

        generatedScript = generatedScript with { SideQuests = resolvedSideQuests };

        // World quest entries: story entries first (from the arc), then the
        // side-quest entries (hidden until the offer dialogue starts them).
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

        // The full arc, then the pointer LAST (the campaign is complete on
        // disk before the switch).
        repo.WriteArc(campaignId, arc);
        repo.SetCurrentCampaign(campaignId);

        return new CampaignSummary(campaignId, meta, arc, dungeonIds);
    }

    /// <summary>
    /// Parses the theme id out of a quest's dungeon id (orchestrator
    /// clarification 3): the id must match <c>^dg_(\w+)_\d{2}$</c> ("dg_crypt_01"
    /// → "crypt"). Quest carries no ThemeId member, so the dungeon-id prefix
    /// IS the theme contract — stub arcs always produce parseable ids; custom
    /// injected arcs must too.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The id is null/empty or does not match the shape above.
    /// </exception>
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
