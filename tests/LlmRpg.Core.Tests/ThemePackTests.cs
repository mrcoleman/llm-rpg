using System.Text.Json;
using System.Text.Json.Nodes;
using LlmRpg.Core;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Tests;

/// <summary>Theme-pack system tests: manifests, content validation, multi-tilesets, per-pack campaign generation, store install/uninstall.</summary>
public static class ThemePackTests
{
    private static readonly string[] BuiltInIds = ["anime_jrpg", "gothic", "high_fantasy"];

    public static void Run()
    {
        CleanupStaleTemp();
        BuiltInPacksLoadWithManifestMetadata();
        LegacyCampaignMetaDefaultsToHighFantasy();
        PacksCarryFullContent();
        GearClassCoverageAndTierPricing();
        MultiTilesetThemesAndVariations();
        IndividualSurfaceTexturesAndMultipleVariants();
        MultiTilesetFloorGenerationAndIo();
        CampaignGenerationUsesSelectedPack();
        PlannedAssetsAndManifestConsistency();
        StoreInstallAndUninstall();
        SideQuestPoiFlagIsAccepted();
    }

    private static void SideQuestPoiFlagIsAccepted()
    {
        // A pack side quest may declare a "poi" flag (with an optional
        // encounter); the loader must keep it as FlagPurpose.Poi instead of
        // rejecting the purpose, so QuestBinder can paint a 'P' tile.
        string tempRoot = NewTempRoot("poi-flag");
        try
        {
            ThemePack hf = ThemePackStore.Default().Load("high_fantasy");
            JsonNode node = JsonNode.Parse(File.ReadAllText(Path.Combine(hf.RootDir, "manifest.json")))!;
            JsonArray flags = node["side_quests"]![0]!["flags"]!.AsArray();
            flags.Add(new JsonObject
            {
                ["name"] = "poi_acceptance_probe",
                ["purpose"] = "poi",
                ["detail"] = "a probe point of interest",
                ["encounter"] = "boss_skeleton_warlord",
            });
            string variantManifest = Path.Combine(tempRoot, "manifest.json");
            File.WriteAllText(variantManifest, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            ThemePack pack = ThemePackLoader.Load(variantManifest);
            FlagDecl poi = pack.SideQuests[0].Flags.Single(f => f.Name == "poi_acceptance_probe");
            Checks.Equal(FlagPurpose.Poi, poi.Purpose, "side-quest 'poi' purpose loads as FlagPurpose.Poi");
            Checks.Equal("boss_skeleton_warlord", poi.Encounter, "side-quest poi encounter is preserved");
            Checks.Equal(3, pack.SideQuests[0].Flags.Count, "the probe flag joins the def's existing flags");
        }
        finally
        {
            SafeDelete(tempRoot);
        }
    }

    private static void CleanupStaleTemp()
    {
        foreach (string dir in Directory.EnumerateDirectories("/tmp/opencode", "theme-tests-*"))
        {
            try { Directory.Delete(dir, recursive: true); } catch { }
        }
    }

    private static void BuiltInPacksLoadWithManifestMetadata()
    {
        ThemePackStore store = ThemePackStore.Default();
        IReadOnlyList<ThemePackInfo> infos = store.List();
        foreach (string id in BuiltInIds)
        {
            ThemePackInfo? info = infos.FirstOrDefault(i => i.Id == id);
            Checks.NotNull(info, $"built-in pack '{id}' is discovered");
            ThemePack pack = store.Load(id);
            Checks.Equal(id, pack.Id, $"pack {id}: id matches directory");
            Checks.True(!string.IsNullOrWhiteSpace(pack.Name), $"pack {id}: manifest name non-empty (UI display name)");
            Checks.True(!string.IsNullOrWhiteSpace(pack.Description), $"pack {id}: manifest description non-empty");
            Checks.True(!string.IsNullOrWhiteSpace(pack.ArtStyle.Description), $"pack {id}: art_style.description non-empty");
        }

        Checks.Equal("Anime Dungeon Crawl", store.Load("anime_jrpg").Name,
            "anime_jrpg manifest UI name is Anime Dungeon Crawl");
        Checks.Equal("High Fantasy", store.Load("high_fantasy").Name, "high_fantasy manifest UI name");
        Checks.Equal("Gothic", store.Load("gothic").Name, "gothic manifest UI name");
    }

    private static void LegacyCampaignMetaDefaultsToHighFantasy()
    {
        CampaignMeta meta = JsonSerializer.Deserialize<CampaignMeta>(
            "{\"name\":\"Old\",\"premise\":null,\"castle_variant\":\"royal\"}")!;
        Checks.Equal("high_fantasy", meta.ThemePack, "old campaign.json without theme_pack defaults to high_fantasy");
    }

    private static void PacksCarryFullContent()
    {
        ThemePackStore store = ThemePackStore.Default();
        foreach (string id in BuiltInIds)
        {
            ThemePack pack = store.Load(id);
            Checks.True(pack.DungeonThemes.Count >= 3, $"pack {id}: at least 3 ordered dungeon themes");
            Checks.True(pack.Races.Count >= 2, $"pack {id}: races declared");
            Checks.True(pack.Classes.Count >= 4, $"pack {id}: classes declared");
            Checks.True(pack.Abilities.Count >= 4, $"pack {id}: abilities declared");
            Checks.True(pack.Items.Count >= 10, $"pack {id}: items declared");
            Checks.True(pack.Bosses.Count >= pack.DungeonThemes.Count, $"pack {id}: bosses cover every theme");
            Checks.True(pack.Town.Locations.Count == 8, $"pack {id}: 8 town location roles");
            Checks.True(pack.Castles.Any(c => c.HasArt), $"pack {id}: at least one castle art pack");
            Checks.True(pack.SideQuests.Count >= 1, $"pack {id}: side quests declared");
            Checks.True(pack.Story.Stub.Opening.Count >= 1, $"pack {id}: story stub copy declared");

            foreach (ThemeDef theme in pack.DungeonThemes)
            {
                Checks.True(DungeonTilesets.TilesetsOf(theme).Count >= 1, $"{id}/{theme.Id}: tilesets declared");
                Checks.True(pack.Bosses.Any(b => b.ThemeId == theme.Id), $"{id}/{theme.Id}: has a boss");
                foreach (string itemId in theme.ItemPool)
                {
                    Checks.True(pack.ItemsById.ContainsKey(itemId), $"{id}/{theme.Id}: pool item '{itemId}' exists");
                }
            }

            foreach (SideQuestDef side in pack.SideQuests)
            {
                Checks.True(pack.NpcsById.ContainsKey(side.Giver), $"{id}: side quest giver '{side.Giver}' exists");
                if (side.Dungeon is SideQuestDungeonTarget.InlineDungeon inline)
                {
                    Checks.True(pack.ThemesById.ContainsKey(inline.ThemeId),
                        $"{id}: side quest inline theme '{inline.ThemeId}' exists");
                }
            }

            // Ensure the active-pack static facades work for each pack.
            using (ThemePackRegistry.Use(pack))
            {
                Checks.Equal(pack.DungeonThemes.Count, ThemeCatalog.V1.Count, $"{id}: ThemeCatalog follows pack");
                Checks.Equal(pack.Items.Count, ItemCatalog.All.Count, $"{id}: ItemCatalog follows pack");
                Checks.Equal(pack.Classes.Count, ClassTree.All.Count, $"{id}: ClassTree follows pack");
                Checks.Equal(pack.Castles.Count, CastleCatalog.All.Count, $"{id}: CastleCatalog follows pack");
                Checks.Equal(pack.AllMonsterArtKeys.Count, MonsterArtMap.AllArtKeys.Count, $"{id}: MonsterArtMap follows pack");
                foreach (ClassDef cls in pack.Classes)
                {
                    Checks.True(CombatAbilities.ForClass(cls.Id, 100).Count == cls.Skills.Count,
                        $"{id}: abilities resolve for class '{cls.Id}'");
                }
            }
        }
    }

    private static void GearClassCoverageAndTierPricing()
    {
        string[] slots = ["weapon", "shield", "head", "armor", "accessory"];
        string[] tiers = ["T1", "T2", "T3", "T4", "T5"];
        var mageFamilies = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["high_fantasy"] = ["mage", "runemaster", "warlock", "archmage", "grand_warlock"],
            ["gothic"] = ["occultist", "hexweaver", "necromancer", "arch_occultist", "lich_lord"],
            ["anime_jrpg"] = ["arcanist", "runeweaver", "hexbinder", "arch_sage", "void_scholar"],
        };

        ThemePackStore store = ThemePackStore.Default();
        foreach (string id in BuiltInIds)
        {
            ThemePack pack = store.Load(id);
            var classIds = pack.Classes.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            foreach (ItemDef item in pack.Items)
            {
                bool isEquipment = slots.Contains(item.Type, StringComparer.Ordinal);
                if (isEquipment)
                {
                    Checks.True(item.Classes is { Count: > 0 },
                        $"{id}/{item.Id}: equipment declares valid classes");
                    foreach (string classId in item.Classes ?? [])
                    {
                        Checks.True(classIds.Contains(classId),
                            $"{id}/{item.Id}: class '{classId}' exists in the pack");
                    }
                }
                else
                {
                    Checks.True(item.Classes is null or { Count: 0 },
                        $"{id}/{item.Id}: non-equipment carries no classes");
                }
            }

            foreach (string tier in tiers)
            {
                foreach (string slot in slots)
                {
                    var covered = pack.Items
                        .Where(i => i.Type == slot && i.Tier == tier)
                        .SelectMany(i => i.Classes ?? [])
                        .ToHashSet(StringComparer.Ordinal);
                    foreach (string classId in classIds)
                    {
                        Checks.True(covered.Contains(classId),
                            $"{id}: {classId} has a {slot} choice at {tier}");
                    }

                    Checks.True(pack.Items.Any(i => i.Type == slot && i.Tier == tier
                        && (i.Classes?.Count ?? 0) == classIds.Count
                        && classIds.All(c => i.AllowsClass(c))),
                        $"{id}: {slot} at {tier} has generic shared gear usable by every class");
                }

                foreach (string classId in classIds)
                {
                    Checks.True(pack.Items.Any(i => i.Tier == tier
                        && (i.Classes?.Count ?? 0) == 1 && i.AllowsClass(classId)),
                        $"{id}: {classId} has class-specific gear at {tier}");
                }
            }

            // Theme-specific: swords exclude the mage lineage; staffs serve
            // both the mage and priest lineups.
            foreach (ItemDef sword in pack.Items.Where(i => i.Type == "weapon"
                && (i.Id.Contains("sword", StringComparison.Ordinal)
                    || i.Name.Contains("sword", StringComparison.OrdinalIgnoreCase))))
            {
                foreach (string mageId in mageFamilies[id])
                {
                    Checks.True(!sword.AllowsClass(mageId),
                        $"{id}/{sword.Id}: mage class '{mageId}' may not wield a sword");
                }
            }
            var staffs = pack.Items.Where(i => i.Type == "weapon"
                && i.Id.Contains("staff", StringComparison.Ordinal)).ToList();
            Checks.True(staffs.Count >= 3, $"{id}: staffs exist across tiers");
            (string MageBase, string PriestBase) bases = id switch
            {
                "high_fantasy" => ("mage", "acolyte"),
                "gothic" => ("occultist", "penitent"),
                _ => ("arcanist", "oracle"),
            };
            CheckStaffIncludes(staffs, pack, bases.MageBase, $"{id}: a staff is usable by mages");
            CheckStaffIncludes(staffs, pack, bases.PriestBase, $"{id}: a staff is usable by priests");

            // Each tier jump is +60%..+120% for every slot.
            foreach (string slot in slots)
            {
                List<int> values = tiers
                    .Select(tier => pack.Items.Where(i => i.Type == slot && i.Tier == tier)
                        .Select(i => i.Value).Distinct().ToList())
                    .Select(v =>
                    {
                        Checks.Equal(1, v.Count, $"{id}: {slot} items share one price per tier");
                        return v.Count > 0 ? v[0] : 0;
                    })
                    .ToList();
                Checks.True(values.All(v => v > 0), $"{id}: {slot} has prices for every tier");
                for (int t = 1; t < values.Count; t++)
                {
                    double increase = (values[t] - values[t - 1]) / (double)values[t - 1];
                    Checks.True(increase >= 0.60 && increase <= 1.20,
                        $"{id}: {slot} {tiers[t - 1]}→{tiers[t]} price jump {increase:P1} is within 60%–120%");
                }
            }
        }

        static void CheckStaffIncludes(List<ItemDef> staffs, ThemePack pack, string baseClassId, string what)
        {
            var family = new HashSet<string>(StringComparer.Ordinal) { baseClassId };
            bool added;
            do
            {
                added = false;
                foreach (ClassDef cls in pack.Classes)
                {
                    if (cls.ParentId is not null && family.Contains(cls.ParentId) && family.Add(cls.Id))
                    {
                        added = true;
                    }
                }
            } while (added);
            Checks.True(staffs.Any(s => family.Any(s.AllowsClass)), what);
        }
    }

    private static void MultiTilesetThemesAndVariations()
    {
        ThemePackStore store = ThemePackStore.Default();
        ThemePack gothic = store.Load("gothic");
        IReadOnlyList<ThemeDef> cryptVariations = gothic.DungeonThemes.Where(t => t.Family == "crypt").ToArray();
        Checks.True(cryptVariations.Count >= 2, "gothic has multiple crypt theme variations");
        Checks.True(cryptVariations.Select(t => t.Id).Distinct().Count() == cryptVariations.Count,
            "gothic crypt variation ids are unique");
        ThemeDef drowned = gothic.ThemeById("drowned_crypt");
        Checks.True(DungeonTilesets.TilesetsOf(drowned).Count >= 3, "drowned_crypt mixes sewer + crypt tilesets");
        Checks.True(DungeonTilesets.TilesetsOf(drowned).Any(t => t.Id == "sewer_crypt"),
            "drowned_crypt declares a mixed sewer-through-crypt tileset");

        ThemePack anime = store.Load("anime_jrpg");
        Checks.True(anime.DungeonThemes.Count >= 4, "anime_jrpg has >3 ordered dungeon themes");
        Checks.True(anime.DungeonThemes.Any(t => DungeonTilesets.TilesetsOf(t).Count >= 3),
            "anime_jrpg has a multi-tileset dungeon theme");
        ThemePack hf = store.Load("high_fantasy");
        Checks.True(hf.DungeonThemes.All(t => DungeonTilesets.TilesetsOf(t).Count == 1),
            "high_fantasy keeps single-tileset themes (legacy-compatible)");
    }

    private static void IndividualSurfaceTexturesAndMultipleVariants()
    {
        ThemePackStore store = ThemePackStore.Default();
        foreach (string id in BuiltInIds)
        {
            ThemePack pack = store.Load(id);
            foreach (ThemeDef theme in pack.DungeonThemes)
            {
                IReadOnlyList<TilesetDef> tilesets = DungeonTilesets.TilesetsOf(theme);
                var allPaths = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < tilesets.Count; i++)
                {
                    TilesetTextures textures = DungeonTilesets.TexturesOf(theme, i);
                    Checks.True(textures.Walls.Count >= 1, $"{id}/{theme.Id}/{tilesets[i].Id}: wall textures declared");
                    Checks.True(textures.Floors.Count >= 1, $"{id}/{theme.Id}/{tilesets[i].Id}: floor textures declared");
                    Checks.True(textures.Ceilings.Count >= 1, $"{id}/{theme.Id}/{tilesets[i].Id}: ceiling textures declared");
                    Checks.True(textures.Doors.Count >= 1, $"{id}/{theme.Id}/{tilesets[i].Id}: door textures declared");
                    foreach (string path in textures.Walls.Concat(textures.Floors).Concat(textures.Ceilings).Concat(textures.Doors))
                    {
                        Checks.True(path.EndsWith(".png", StringComparison.Ordinal), $"{id}/{theme.Id}: texture '{path}' is a PNG");
                        Checks.True(allPaths.Add(path), $"{id}/{theme.Id}: texture path '{path}' is unique");
                    }
                    Checks.True(textures.Walls.All(p => Path.GetFileName(p).StartsWith("wall_", StringComparison.Ordinal)),
                        $"{id}/{theme.Id}: wall paths use the wall_ prefix");
                    Checks.True(textures.Floors.All(p => Path.GetFileName(p).StartsWith("floor_", StringComparison.Ordinal)),
                        $"{id}/{theme.Id}: floor paths use the floor_ prefix");
                    Checks.True(textures.Ceilings.All(p => Path.GetFileName(p).StartsWith("ceiling_", StringComparison.Ordinal)),
                        $"{id}/{theme.Id}: ceiling paths use the ceiling_ prefix");
                    Checks.True(textures.Doors.All(p => Path.GetFileName(p).StartsWith("door_", StringComparison.Ordinal)),
                        $"{id}/{theme.Id}: door paths use the door_ prefix");
                }
            }
        }

        ThemePack hf = store.Load("high_fantasy");
        ThemeDef crypt = hf.ThemeById("crypt");
        TilesetTextures defaults = DungeonTilesets.TexturesOf(crypt, 0);
        Checks.Equal("themes/crypt/wall_01.png", defaults.Walls[0], "single-tileset default wall path");
        Checks.Equal("themes/crypt/floor_01.png", defaults.Floors[0], "single-tileset default floor path");
        Checks.Equal("themes/crypt/ceiling_01.png", defaults.Ceilings[0], "single-tileset default ceiling path");
        Checks.Equal("themes/crypt/door_01.png", defaults.Doors[0], "single-tileset default door path");

        ThemePack gothic = store.Load("gothic");
        ThemeDef drowned = gothic.ThemeById("drowned_crypt");
        TilesetTextures multiDefault = DungeonTilesets.TexturesOf(drowned, 0);
        Checks.Equal("themes/drowned_crypt/tilesets/flooded_tombs/wall_01.png", multiDefault.Walls[0],
            "multi-tileset default wall path nests under the tileset id");

        string tempRoot = NewTempRoot("variants");
        try
        {
            string manifestPath = Path.Combine(hf.RootDir, "manifest.json");
            JsonNode node = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            JsonObject tileset = node["dungeon_themes"]![0]!["tilesets"]![0]!.AsObject();
            tileset.Remove("art");
            tileset["walls"] = 2;
            tileset["floors"] = new JsonArray("themes/crypt/floor_a.png", "themes/crypt/floor_b.png");
            tileset["ceilings"] = "themes/crypt/ceiling_custom.png";
            tileset["doors"] = 2;
            string variantManifest = Path.Combine(tempRoot, "manifest.json");
            File.WriteAllText(variantManifest, node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            ThemePack pack = ThemePackLoader.Load(variantManifest);
            ThemeDef theme = pack.ThemeById("crypt");
            TilesetTextures textures = DungeonTilesets.TexturesOf(theme, 0);
            Checks.Equal("themes/crypt/wall_01.png,themes/crypt/wall_02.png",
                string.Join(',', textures.Walls), "numeric texture count expands to default variant paths");
            Checks.Equal("themes/crypt/floor_a.png,themes/crypt/floor_b.png",
                string.Join(',', textures.Floors), "explicit floor texture list loads in order");
            Checks.Equal("themes/crypt/ceiling_custom.png",
                string.Join(',', textures.Ceilings), "single explicit ceiling texture path loads");
            Checks.Equal("themes/crypt/door_01.png,themes/crypt/door_02.png",
                string.Join(',', textures.Doors), "numeric door count expands to default variant paths");

            IReadOnlyList<ThemeAssetSpec> specs = ThemeAssetPlanner.Enumerate(pack);
            ThemeAssetSpec[] cryptSpecs = specs
                .Where(s => s.Kind == "tileset" && s.Path.StartsWith("themes/crypt/", StringComparison.Ordinal))
                .ToArray();
            Checks.Equal(7, cryptSpecs.Length, "planner enumerates every individual texture variant");
            Checks.Equal(2, cryptSpecs.Count(s => s.SurfaceRole == "wall"), "planner emits both wall variants");
            Checks.Equal(2, cryptSpecs.Count(s => s.SurfaceRole == "floor"), "planner emits both floor variants");
            Checks.Equal(1, cryptSpecs.Count(s => s.SurfaceRole == "ceiling"), "planner emits the ceiling variant");
            Checks.Equal(2, cryptSpecs.Count(s => s.SurfaceRole == "door"), "planner emits both door variants");
        }
        finally
        {
            SafeDelete(tempRoot);
        }
    }

    private static void MultiTilesetFloorGenerationAndIo()
    {
        ThemePackStore store = ThemePackStore.Default();
        ThemePack gothic = store.Load("gothic");
        ThemeDef drowned = gothic.ThemeById("drowned_crypt");

        using (ThemePackRegistry.Use(gothic))
        {
            DungeonRequest request = new("dg_drowned_01", "drowned_crypt", Floors: 2, Level: 3, Seed: 777);
            DungeonFile dungeon = DungeonGenerator.Generate(request);
            foreach (FloorFile floor in dungeon.Floors)
            {
                Checks.NotNull(floor.TilesetCells, $"drowned_crypt floor {floor.Index}: tileset cells assigned");
                string[] rows = floor.TilesetCells!.Split('\n');
                Checks.Equal(floor.Height, rows.Length, $"drowned_crypt floor {floor.Index}: tileset rows match height");
                Checks.True(rows.All(r => r.Length == floor.Width),
                    $"drowned_crypt floor {floor.Index}: tileset row widths match");
                var used = new HashSet<int>();
                for (int y = 0; y < floor.Height; y++)
                {
                    for (int x = 0; x < floor.Width; x++)
                    {
                        int idx = DungeonTilesets.IndexAt(floor, x, y);
                        Checks.True(idx >= 0 && idx < DungeonTilesets.TilesetsOf(drowned).Count,
                            $"drowned_crypt floor {floor.Index}: tileset index {idx} in range");
                        used.Add(idx);
                    }
                }
                Checks.True(used.Count >= 2, $"drowned_crypt floor {floor.Index}: multiple tilesets represented");
            }

            string json = DungeonFileIo.ToJson(dungeon);
            DungeonFile roundTrip = DungeonFileIo.FromJson(json);
            Checks.Equal(json, DungeonFileIo.ToJson(roundTrip), "multi-tileset dungeon round-trips byte-identically");
            Checks.Equal(JsonSerializer.Serialize(dungeon.Floors[0].TilesetCells), JsonSerializer.Serialize(roundTrip.Floors[0].TilesetCells),
                "tileset_cells survives JSON round-trip");

            DungeonFile again = DungeonGenerator.Generate(request);
            Checks.Equal(DungeonFileIo.ToJson(dungeon), DungeonFileIo.ToJson(again),
                "multi-tileset assignment is deterministic for the same seed");
        }

        ThemePack hf = store.Load("high_fantasy");
        using (ThemePackRegistry.Use(hf))
        {
            DungeonFile legacy = DungeonGenerator.Generate(new DungeonRequest("dg_crypt_01", "crypt", 1, 1, 42));
            Checks.True(legacy.Floors[0].TilesetCells is null, "single-tileset floor has no tileset_cells");
            Checks.True(!DungeonFileIo.ToJson(legacy).Contains("tileset_cells", StringComparison.Ordinal),
                "single-tileset dungeon JSON remains legacy-compatible");
        }
    }

    private static void CampaignGenerationUsesSelectedPack()
    {
        ThemePackStore store = ThemePackStore.Default();
        string tempRoot = NewTempRoot("campaigns");
        try
        {
            SaveRepository repo = new(tempRoot);
            foreach (string id in BuiltInIds)
            {
                ThemePack pack = store.Load(id);
                CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                    Name: $"Campaign {id}", Premise: "theme pack test", Seed: 4242, Repo: repo,
                    Arc: null, ThemePackId: pack.Id));

                Checks.Equal(id, summary.Meta.ThemePack, $"{id}: campaign meta records the theme pack id");
                Checks.Equal($"campaign_{4242:x8}", summary.Id, $"{id}: campaign id deterministic");
                Checks.True(summary.Arc.Quests.Count >= 4, $"{id}: arc has 4–8 story quests");
                Checks.True(pack.Castles.Any(c => c.Id == summary.Arc.CastleVariant),
                    $"{id}: arc castle variant belongs to the pack");

                foreach (Quest quest in summary.Arc.Quests)
                {
                    string themeId = ParseThemeId(quest.Dungeon);
                    Checks.True(pack.ThemesById.ContainsKey(themeId),
                        $"{id}: quest theme '{themeId}' belongs to the pack");
                    if (quest.BossId is not null)
                    {
                        BossDef boss = pack.BossesById[quest.BossId];
                        Checks.Equal(themeId, boss.ThemeId, $"{id}: final boss theme matches quest theme");
                    }

                    DungeonFile dungeon = repo.ReadDungeon(summary.Id, quest.Dungeon);
                    Checks.Equal(themeId, dungeon.ThemeId, $"{id}: saved dungeon uses quest theme");
                    ThemeDef theme = pack.ThemeById(themeId);
                    if (DungeonTilesets.TilesetsOf(theme).Count > 1)
                    {
                        Checks.True(dungeon.Floors.All(f => f.TilesetCells is not null),
                            $"{id}/{quest.Dungeon}: multi-tileset floors persisted");
                    }
                }

                WorldState world = repo.ReadWorld(summary.Id);
                foreach (SideQuestDef side in pack.SideQuests)
                {
                    Checks.True(world.Quests.Any(q => q.Id == side.Id),
                        $"{id}: side quest '{side.Id}' seeded from pack");
                }

                PartyFile party = repo.ReadParty(summary.Id);
                var races = pack.Races.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
                var baseClasses = pack.Classes.Where(c => c.Tier == "base").Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
                foreach (Character member in party.Active.Concat(party.Reserves))
                {
                    Checks.True(races.Contains(member.Race), $"{id}: roster race '{member.Race}' belongs to pack");
                    Checks.True(baseClasses.Contains(member.ClassId), $"{id}: roster class '{member.ClassId}' belongs to pack");
                }
            }
        }
        finally
        {
            SafeDelete(tempRoot);
        }
    }

    private static void PlannedAssetsAndManifestConsistency()
    {
        ThemePackStore store = ThemePackStore.Default();
        foreach (string id in BuiltInIds)
        {
            ThemePack pack = store.Load(id);
            IReadOnlyList<ThemeAssetSpec> specs = ThemeAssetPlanner.Enumerate(pack);
            var paths = specs.Select(s => s.Path).ToArray();
            Checks.Equal(paths.Length, paths.Distinct(StringComparer.Ordinal).Count(),
                $"{id}: all planned asset paths unique");
            Checks.True(specs.All(s => s.Kind != "style_reference"),
                $"{id}: packs do not plan style/mood reference image targets");
            ThemeAssetSpec[] textureSpecs = specs.Where(s => s.Kind == "tileset").ToArray();
            int expectedTextureCount = pack.DungeonThemes.Sum(theme =>
            {
                int tilesetCount = DungeonTilesets.TilesetsOf(theme).Count;
                return Enumerable.Range(0, tilesetCount).Sum(i => DungeonTilesets.TexturePaths(theme, i).Count)
                    + DungeonTilesets.HazardTexturePaths(theme).Count;
            });
            Checks.Equal(expectedTextureCount, textureSpecs.Length, $"{id}: individual tileset texture slots planned");
            Checks.Equal(expectedTextureCount, textureSpecs.Select(s => s.Path).Distinct(StringComparer.Ordinal).Count(),
                $"{id}: every individual tileset texture path is unique");

            // Every declared impassable floor has a theme-level floor texture
            // slot in the asset list, using the theme's hazard set.
            foreach (ThemeDef theme in pack.DungeonThemes)
            {
                foreach ((TileCode hazard, string hazardPath) in DungeonTilesets.HazardTexturesOf(theme))
                {
                    ThemeAssetSpec? hazardSpec = textureSpecs.FirstOrDefault(s => s.Path == hazardPath);
                    Checks.NotNull(hazardSpec, $"{id}/{theme.Id}: hazard floor texture '{hazardPath}' is planned");
                    if (hazardSpec is not null)
                    {
                        Checks.Equal(TileRules.ImpassableFloorName(hazard), hazardSpec.SurfaceRole,
                            $"{id}/{theme.Id}: hazard floor texture role matches '{hazard}'");
                        Checks.True(hazardSpec.Kind == "tileset",
                            $"{id}/{theme.Id}: hazard floor texture is a tileset asset");
                    }
                }
            }
            foreach (ThemeAssetSpec texture in textureSpecs)
            {
                Checks.NotNull(texture.SurfaceRole, $"{id}: tileset texture '{texture.Path}' declares a surface role");
                Checks.True(texture.SurfaceRole is "wall" or "floor" or "ceiling" or "door"
                        or "water" or "sewage" or "pit" or "lava" or "mire" or "void",
                    $"{id}: tileset texture '{texture.Path}' role '{texture.SurfaceRole}' is valid");
                Checks.Equal(512, texture.Width, $"{id}: tileset texture '{texture.Path}' width");
                Checks.Equal(512, texture.Height, $"{id}: tileset texture '{texture.Path}' height");
                Checks.True(texture.Prompt.StartsWith("Subject:", StringComparison.Ordinal)
                    && texture.Prompt.Contains("\n\nStyle:", StringComparison.Ordinal),
                    $"{id}: tileset texture '{texture.Path}' prompt uses Subject/Style natural-language framing");
                Checks.True(texture.Prompt.Contains("orthographic", StringComparison.OrdinalIgnoreCase),
                    $"{id}: tileset texture '{texture.Path}' prompt requests an orthographic view");
                Checks.True(!texture.Prompt.Contains("2x2", StringComparison.OrdinalIgnoreCase)
                    && !texture.Prompt.Contains("atlas", StringComparison.OrdinalIgnoreCase)
                    && !texture.Prompt.Contains("quadrant", StringComparison.OrdinalIgnoreCase),
                    $"{id}: tileset texture '{texture.Path}' prompt does not request a 2x2 atlas");
                if (texture.SurfaceRole != "door")
                {
                    Checks.True(texture.Prompt.Contains("seamless repeating game material texture", StringComparison.OrdinalIgnoreCase)
                        && texture.Prompt.Contains("tileable diffuse albedo", StringComparison.OrdinalIgnoreCase)
                        && texture.Prompt.Contains("pattern continues past all four edges", StringComparison.OrdinalIgnoreCase),
                        $"{id}: tileset texture '{texture.Path}' prompt requests a seamless material texture");
                }
                else
                {
                    Checks.True(texture.Prompt.Contains("door", StringComparison.OrdinalIgnoreCase)
                        && texture.Prompt.Contains("front orthographic elevation", StringComparison.OrdinalIgnoreCase),
                        $"{id}: tileset texture '{texture.Path}' door prompt describes a front-on door");
                }
            }
            ThemeAssetSpec[] backdrops = specs.Where(s => s.Kind == "ui_class_backdrop").ToArray();
            Checks.True(backdrops.Length > 0, $"{id}: class backdrop slots planned");
            foreach (ThemeAssetSpec backdrop in backdrops)
            {
                Checks.True(backdrop.Prompt.Contains("EMPTY environment background plate", StringComparison.OrdinalIgnoreCase)
                    && backdrop.Prompt.Contains("completely uninhabited", StringComparison.OrdinalIgnoreCase)
                    && backdrop.Prompt.Contains("no humans", StringComparison.OrdinalIgnoreCase)
                    && backdrop.Prompt.Contains("no characters", StringComparison.OrdinalIgnoreCase)
                    && backdrop.Prompt.Contains("no people", StringComparison.OrdinalIgnoreCase)
                    && backdrop.Prompt.Contains("nobody is present", StringComparison.OrdinalIgnoreCase),
                    $"{id}: class backdrop '{backdrop.Path}' prompt is an empty environment with no humans/characters");
                Checks.True(!backdrop.Prompt.Contains("hero card", StringComparison.OrdinalIgnoreCase),
                    $"{id}: class backdrop '{backdrop.Path}' prompt avoids hero art that implies a character");
                foreach (ClassDef baseClass in pack.Classes.Where(c => c.Tier == "base"))
                {
                    Checks.True(!backdrop.Prompt.Contains(baseClass.Flavor, StringComparison.OrdinalIgnoreCase)
                        || string.IsNullOrWhiteSpace(baseClass.Flavor),
                        $"{id}: class backdrop '{backdrop.Path}' prompt omits character-describing class flavor");
                }
            }
            Checks.True(specs.Any(s => s.Kind == "portrait_character"), $"{id}: character portrait slots planned");
            ThemeAssetSpec border = specs.Single(s => s.Kind == "ui_card_border");
            Checks.True(border.RequiresAlpha, $"{id}: UI border slot requires alpha");
            Checks.True(border.Prompt.Contains("transparency", StringComparison.OrdinalIgnoreCase)
                && border.Prompt.Contains("alpha channel", StringComparison.OrdinalIgnoreCase),
                $"{id}: UI border prompt requests an alpha background/center");
            Checks.True(border.Prompt.Contains(pack.ArtStyle.Description, StringComparison.Ordinal),
                $"{id}: UI border prompt includes the pack's art-style description");
            Checks.True(!border.Prompt.Contains("reference image", StringComparison.OrdinalIgnoreCase),
                $"{id}: UI border prompt does not mention reference images");
            Checks.True(border.Prompt.Contains("tile", StringComparison.OrdinalIgnoreCase)
                && border.Prompt.Contains("seam", StringComparison.OrdinalIgnoreCase),
                $"{id}: UI border prompt instructs tileable non-corner edges without seams");
            Checks.True(!border.Prompt.Contains(" no frame.", StringComparison.OrdinalIgnoreCase),
                $"{id}: UI border prompt does not include the conflicting 'no frame' negative");

            ThemeAssetSpec[] pieces = specs.Where(s => s.Kind == "ui_card_border_piece").ToArray();
            Checks.Equal(ThemeAssetPlanner.CardBorderPieces.Count, pieces.Length,
                $"{id}: every card-border piece is planned");
            foreach (ThemeAssetSpec piece in pieces)
            {
                Checks.Equal(ThemeAssetPlanner.CardBorderSourcePath, piece.DerivedFrom,
                    $"{id}: border piece '{piece.Path}' is derived from the border source (not a separate image call)");
                Checks.True(piece.Prompt.StartsWith("Derived by slicing", StringComparison.Ordinal),
                    $"{id}: border piece '{piece.Path}' carries a derived-crop prompt note");
                Checks.True(ThemeAssetPlanner.TryGetCardBorderPiece(piece.Path, out CardBorderPiece? def) && def is not null,
                    $"{id}: border piece '{piece.Path}' has a crop definition");
                Checks.Equal(def!.Width, piece.Width, $"{id}: border piece '{piece.Path}' width matches crop");
                Checks.Equal(def.Height, piece.Height, $"{id}: border piece '{piece.Path}' height matches crop");
            }

            foreach (string alphaKind in new[] { "monster_art", "boss_art", "decor", "poi_marker", "portrait_npc", "portrait_character", "portrait_occupant" })
            {
                ThemeAssetSpec[] alphaSpecs = specs.Where(s => s.Kind == alphaKind).ToArray();
                Checks.True(alphaSpecs.Length > 0, $"{id}: has '{alphaKind}' assets");
                foreach (ThemeAssetSpec spec in alphaSpecs)
                {
                    Checks.True(spec.RequiresAlpha, $"{id}: {alphaKind} '{spec.Path}' requires alpha");
                    Checks.True(spec.Prompt.Contains("transparency", StringComparison.OrdinalIgnoreCase)
                        && spec.Prompt.Contains("alpha channel", StringComparison.OrdinalIgnoreCase),
                        $"{id}: {alphaKind} '{spec.Path}' prompt requests a transparent alpha background");
                }
            }

            Checks.True(specs.Where(s => s.Category is "ui" or "theme" or "monster" or "boss" or "portrait" or "castle" or "town")
                .All(s => !string.IsNullOrWhiteSpace(s.Prompt) || s.Format == "wav"),
                $"{id}: image slots carry generation prompts");
            string expectedSurfaceStyle = string.IsNullOrWhiteSpace(pack.ArtStyle.SurfaceStyle)
                ? "Hand-painted fantasy game material texture, broad opaque brushwork, matte finish, even mid-tone values."
                : pack.ArtStyle.SurfaceStyle!;
            foreach (ThemeAssetSpec imageSpec in specs.Where(s => s.Format == "png" && s.DerivedFrom is null))
            {
                Checks.True(
                    imageSpec.Kind == "tileset"
                        ? imageSpec.Prompt.Contains(expectedSurfaceStyle, StringComparison.Ordinal)
                        : imageSpec.Prompt.Contains(pack.ArtStyle.Description, StringComparison.Ordinal),
                    $"{id}: '{imageSpec.Path}' prompt includes the pack's art-style guidance");
                Checks.True(!imageSpec.Prompt.Contains("reference image", StringComparison.OrdinalIgnoreCase),
                    $"{id}: '{imageSpec.Path}' prompt does not mention reference images");
            }

            AssetManifest manifest = ThemeAssetPlanner.ToManifest(pack);
            // Validate the generated manifest against the active pack's catalogs.
            using (ThemePackRegistry.Use(pack))
            {
                string path = Path.Combine(pack.RootDir, "asset-manifest.json");
                Checks.True(File.Exists(path), $"{id}: pack has asset-manifest.json");
                AssetManifest onDisk = AssetManifestLoader.Load(
                    path, validMonsterArtKeys: MonsterArtMap.AllArtKeys,
                    validCharacterKeys: PortraitCatalog.CharacterPortraitKeys);
                Checks.Equal(
                    JsonSerializer.Serialize(manifest),
                    JsonSerializer.Serialize(onDisk),
                    $"{id}: asset-manifest.json matches the pack-derived manifest");
            }
        }
    }

    private static void StoreInstallAndUninstall()
    {
        string tempRoot = NewTempRoot("store");
        try
        {
            string userRoot = Path.Combine(tempRoot, "user-themes");
            string sourceRoot = Path.Combine(tempRoot, "source-pack");
            Directory.CreateDirectory(sourceRoot);
            ThemePack hf = ThemePackStore.Default().Load("high_fantasy");
            string manifestPath = Path.Combine(hf.RootDir, "manifest.json");
            JsonNode node = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            node["id"] = "test_pack";
            node["name"] = "Test Pack";
            File.WriteAllText(Path.Combine(sourceRoot, "manifest.json"), node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

            ThemePackStore store = new(ThemePackStore.ResolveDefaultBuiltInRoot(), userRoot);
            string installed = store.Install(sourceRoot);
            Checks.Equal(Path.Combine(userRoot, "test_pack"), installed, "install copies pack into user themes dir");
            Checks.True(store.List().Any(i => i.Id == "test_pack" && !i.IsBuiltIn), "installed pack discovered as user pack");
            Checks.Equal("Test Pack", store.Load("test_pack").Name, "installed pack loads manifest name");
            Checks.True(ThrowsInner<InvalidOperationException>(() => store.Install(sourceRoot)), "install refuses overwrite without force");
            store.Install(sourceRoot, force: true); // force overwrite ok
            store.Uninstall("test_pack");
            Checks.True(!store.List().Any(i => i.Id == "test_pack"), "uninstall removes user pack");

            // Installing a corrupt pack fails validation and leaves nothing behind.
            string badRoot = Path.Combine(tempRoot, "bad-pack");
            Directory.CreateDirectory(badRoot);
            File.WriteAllText(Path.Combine(badRoot, "manifest.json"), "{\"schema_version\": 1, \"id\": \"bad\"}");
            Checks.True(ThrowsInner<ArgumentException>(() => store.Install(badRoot)),
                "install rejects invalid pack data");
            Checks.True(!Directory.Exists(Path.Combine(userRoot, "bad")), "invalid pack install leaves no dir");
        }
        finally
        {
            SafeDelete(tempRoot);
        }
    }

    private static string ParseThemeId(string dungeonId)
    {
        int start = dungeonId.IndexOf('_') + 1;
        int end = dungeonId.LastIndexOf('_');
        return start > 0 && end > start ? dungeonId[start..end] : dungeonId;
    }

    private static bool ThrowsInner<T>(Action action) where T : Exception
    {
        try
        {
            action();
            return false;
        }
        catch (T)
        {
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string NewTempRoot(string label)
    {
        string dir = Path.Combine("/tmp/opencode", $"theme-tests-{label}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void SafeDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }
}
