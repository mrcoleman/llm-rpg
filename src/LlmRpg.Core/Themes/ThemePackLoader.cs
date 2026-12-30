using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Combat;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Themes;

// Theme pack loader + validator. Reads <pack>/manifest.json (schema_version 1; legacy theme.json fallback),
// deserializes snake_case DTOs, validates schema + cross-references + asset
// path shapes, and returns an immutable ThemePack. Every failure throws
// ArgumentException / JsonException naming the offending value/path (the
// AssetManifestLoader idiom).

/// <summary>
/// Loads and validates theme packs from <c>manifest.json</c> directories.
/// </summary>
public static class ThemePackLoader
{
    public const int SchemaVersion = 1;
    public const string ThemeFileName = "manifest.json";
    public const string LegacyThemeFileName = "theme.json";

    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$", RegexOptions.Compiled);

    private static readonly string[] RequiredTownRoles =
    [
        "guild", "blacksmith", "apothecary", "inn", "cathedral", "castle", "labyrinth", "tavern",
    ];

    private static readonly string[] RequiredNpcIds =
    [
        "guildmaster", "innkeeper", "inn_patron", "barkeep", "drunkard",
        "veteran_patron", "priest", "castle_ruler", "castle_warden", "castle_sage",
    ];

    private static readonly string[] ItemTypes =
    [
        "weapon", "shield", "head", "armor", "accessory", "consumable", "material", "treasure",
    ];

    private static readonly string[] AbilityTargets =
    [
        "enemy", "ally", "self", "all_enemies", "all_allies",
    ];

    private static readonly string[] AbilityEffects = ["damage", "heal", "support"];
    private static readonly string[] AbilityKinds = ["skill", "spell"];
    private static readonly string[] StatusKinds = ["stun", "freeze", "burn", "poison", "curse"];
    private static readonly string[] Elements = ["fire", "ice", "volt", "holy", "dark"];

    /// <summary>
    /// Loads a pack directory (or the <c>manifest.json</c> file itself).
    /// </summary>
    public static ThemePack Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        string dir;
        string file;
        if (Directory.Exists(path))
        {
            dir = Path.GetFullPath(path);
            file = ResolveManifestFile(dir);
        }
        else
        {
            file = Path.GetFullPath(path);
            dir = Path.GetDirectoryName(file) ?? throw new ArgumentException($"Invalid theme pack path '{path}'.", nameof(path));
        }

        if (file.Length == 0)
        {
            throw new FileNotFoundException(
                $"No theme manifest found in '{dir}' (expected {ThemeFileName}).", Path.Combine(dir, ThemeFileName));
        }

        if (!File.Exists(file))
        {
            throw new FileNotFoundException($"Theme pack file not found: '{file}'.", file);
        }

        string json = File.ReadAllText(file);
        ThemePackDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ThemePackDto>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new JsonException($"Malformed theme pack '{file}': {ex.Message}");
        }

        if (dto is null)
        {
            throw new JsonException($"Theme pack '{file}' is null — expected a JSON object.");
        }

        return Build(dto, dir, file);
    }

    /// <summary>Resolves the manifest file in <paramref name="dir"/> (manifest.json, legacy theme.json fallback).</summary>
    public static string ResolveManifestFile(string dir)
    {
        string canonical = Path.Combine(dir, ThemeFileName);
        if (File.Exists(canonical)) return canonical;
        string legacy = Path.Combine(dir, LegacyThemeFileName);
        if (File.Exists(legacy)) return legacy;
        return string.Empty;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // ═══════════════════════════════════════════════════════════════════
    // DTOs (snake_case)
    // ═══════════════════════════════════════════════════════════════════

    private sealed record ThemePackDto(
        [property: JsonPropertyName("schema_version")] int SchemaVersion,
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("version")] string? Version,
        [property: JsonPropertyName("author")] string? Author,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("art_style")] ArtStyleDto? ArtStyle,
        [property: JsonPropertyName("town")] TownDto? Town,
        [property: JsonPropertyName("races")] List<RaceDto>? Races,
        [property: JsonPropertyName("classes")] List<ClassDto>? Classes,
        [property: JsonPropertyName("abilities")] List<AbilityDto>? Abilities,
        [property: JsonPropertyName("items")] List<ItemDto>? Items,
        [property: JsonPropertyName("consumable_effects")] List<ConsumableEffectDto>? ConsumableEffects,
        [property: JsonPropertyName("blacksmith_recipes")] List<RecipeDto>? Recipes,
        [property: JsonPropertyName("dungeon_themes")] List<ThemeDto>? DungeonThemes,
        [property: JsonPropertyName("bestiary")] List<BestiaryDto>? Bestiary,
        [property: JsonPropertyName("bosses")] List<BossDto>? Bosses,
        [property: JsonPropertyName("npcs")] List<NpcDto>? Npcs,
        [property: JsonPropertyName("castles")] List<CastleDto>? Castles,
        [property: JsonPropertyName("side_quests")] List<SideQuestDto>? SideQuests,
        [property: JsonPropertyName("story")] StoryDto? Story);

    private sealed record ArtStyleDto(
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("prefix")] string? Prefix,
        [property: JsonPropertyName("negative")] string? Negative,
        [property: JsonPropertyName("tileset_prefix")] string? TilesetPrefix,
        [property: JsonPropertyName("surface_style")] string? SurfaceStyle);

    private sealed record TownDto(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("tagline")] string? Tagline,
        [property: JsonPropertyName("locations")] List<TownLocationDto>? Locations);

    private sealed record TownLocationDto(
        [property: JsonPropertyName("role")] string? Role,
        [property: JsonPropertyName("label")] string? Label,
        [property: JsonPropertyName("flavor")] string? Flavor,
        [property: JsonPropertyName("art")] string? Art);

    private sealed record RaceDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("modifiers")] GrowthDto? Modifiers);

    private sealed record GrowthDto(
        [property: JsonPropertyName("str")] int Str,
        [property: JsonPropertyName("vit")] int Vit,
        [property: JsonPropertyName("int")] int Int,
        [property: JsonPropertyName("wis")] int Wis,
        [property: JsonPropertyName("agi")] int Agi,
        [property: JsonPropertyName("luc")] int Luc);

    private sealed record SkillDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("min_level")] int MinLevel,
        [property: JsonPropertyName("tp_cost")] int TpCost);

    private sealed record ClassDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("tier")] string? Tier,
        [property: JsonPropertyName("parent_id")] string? ParentId,
        [property: JsonPropertyName("min_level")] int MinLevel,
        [property: JsonPropertyName("base")] GrowthDto? Base,
        [property: JsonPropertyName("growth")] GrowthDto? Growth,
        [property: JsonPropertyName("base_hp")] int BaseHp,
        [property: JsonPropertyName("base_tp")] int BaseTp,
        [property: JsonPropertyName("flavor")] string? Flavor,
        [property: JsonPropertyName("skills")] List<SkillDto>? Skills);

    private sealed record StatusDto(
        [property: JsonPropertyName("kind")] string? Kind,
        [property: JsonPropertyName("base_chance")] double BaseChance);

    private sealed record AbilityDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("kind")] string? Kind,
        [property: JsonPropertyName("min_level")] int MinLevel,
        [property: JsonPropertyName("tp_cost")] int TpCost,
        [property: JsonPropertyName("target")] string? Target,
        [property: JsonPropertyName("effect")] string? Effect,
        [property: JsonPropertyName("power_percent")] int PowerPercent,
        [property: JsonPropertyName("element")] string? Element,
        [property: JsonPropertyName("hits")] int Hits,
        [property: JsonPropertyName("crit_bonus_points")] int CritBonusPoints,
        [property: JsonPropertyName("statuses")] List<StatusDto>? Statuses,
        [property: JsonPropertyName("grant_guard")] bool GrantGuard,
        [property: JsonPropertyName("self_guard")] bool SelfGuard,
        [property: JsonPropertyName("cleanse")] bool Cleanse);

    private sealed record ItemBonusDto(
        [property: JsonPropertyName("atk")] int Atk,
        [property: JsonPropertyName("def")] int Def,
        [property: JsonPropertyName("str")] int Str,
        [property: JsonPropertyName("vit")] int Vit,
        [property: JsonPropertyName("int")] int Int,
        [property: JsonPropertyName("wis")] int Wis,
        [property: JsonPropertyName("agi")] int Agi,
        [property: JsonPropertyName("luc")] int Luc);

    private sealed record ItemDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("tier")] string? Tier,
        [property: JsonPropertyName("type")] string? Type,
        [property: JsonPropertyName("bonus")] ItemBonusDto? Bonus,
        [property: JsonPropertyName("value")] int Value,
        [property: JsonPropertyName("classes")] List<string>? Classes);

    private sealed record ConsumableEffectDto(
        [property: JsonPropertyName("item_id")] string? ItemId,
        [property: JsonPropertyName("heal_flat")] int HealFlat,
        [property: JsonPropertyName("heal_percent")] int HealPercent,
        [property: JsonPropertyName("restore_tp")] int RestoreTp,
        [property: JsonPropertyName("cure_statuses")] List<string>? CureStatuses,
        [property: JsonPropertyName("grants_guard")] bool GrantsGuard);

    private sealed record RecipeDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("kind")] string? Kind,
        [property: JsonPropertyName("output_item_id")] string? OutputItemId,
        [property: JsonPropertyName("inputs")] List<InventoryItemDto>? Inputs,
        [property: JsonPropertyName("gold_cost")] int GoldCost,
        [property: JsonPropertyName("shard_cost")] int ShardCost);

    private sealed record InventoryItemDto(
        [property: JsonPropertyName("item_id")] string? ItemId,
        [property: JsonPropertyName("qty")] int Qty);

    private sealed record SurfaceMaterialsDto(
        [property: JsonPropertyName("wall")] string? Wall,
        [property: JsonPropertyName("floor")] string? Floor,
        [property: JsonPropertyName("ceiling")] string? Ceiling);

    private sealed record TilesetDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("weight")] int Weight,
        [property: JsonPropertyName("art")] string? Art,
        [property: JsonPropertyName("walls")] JsonElement? Walls,
        [property: JsonPropertyName("floors")] JsonElement? Floors,
        [property: JsonPropertyName("ceilings")] JsonElement? Ceilings,
        [property: JsonPropertyName("doors")] JsonElement? Doors,
        [property: JsonPropertyName("surface_materials")] SurfaceMaterialsDto? SurfaceMaterials);

    private sealed record PartyDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("min_size")] int MinSize,
        [property: JsonPropertyName("max_size")] int MaxSize,
        [property: JsonPropertyName("species")] List<string>? Species);

    private sealed record BandDto(
        [property: JsonPropertyName("level_band_index")] int LevelBandIndex,
        [property: JsonPropertyName("parties")] List<PartyDto>? Parties);

    private sealed record ThemeDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("family")] string? Family,
        [property: JsonPropertyName("display_name")] string? DisplayName,
        [property: JsonPropertyName("elemental_hook")] string? ElementalHook,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("story_role")] string? StoryRole,
        [property: JsonPropertyName("name_fragments")] List<string>? NameFragments,
        [property: JsonPropertyName("impassable_floors")] List<string>? ImpassableFloors,
        [property: JsonPropertyName("tilesets")] List<TilesetDto>? Tilesets,
        [property: JsonPropertyName("item_pool")] List<string>? ItemPool,
        [property: JsonPropertyName("gear_pools")] List<List<string>>? GearPools,
        [property: JsonPropertyName("bands")] List<BandDto>? Bands);

    private sealed record BestiaryDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("art_key")] string? ArtKey);

    private sealed record BossDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("theme_id")] string? ThemeId,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("minion_species")] List<string>? MinionSpecies,
        [property: JsonPropertyName("minion_count_min")] int MinionCountMin,
        [property: JsonPropertyName("minion_count_max")] int MinionCountMax,
        [property: JsonPropertyName("loot_item_ids")] List<string>? LootItemIds,
        [property: JsonPropertyName("loot_shards")] int LootShards,
        [property: JsonPropertyName("art_key")] string? ArtKey);

    private sealed record NpcDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("role")] string? Role,
        [property: JsonPropertyName("location")] string? Location,
        [property: JsonPropertyName("tone_hint")] string? ToneHint,
        [property: JsonPropertyName("persona")] string? Persona,
        [property: JsonPropertyName("canned_lines")] List<string>? CannedLines,
        [property: JsonPropertyName("thinking_flavor")] string? ThinkingFlavor);

    private sealed record CastleDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("display_name")] string? DisplayName,
        [property: JsonPropertyName("tone")] string? Tone,
        [property: JsonPropertyName("has_art")] bool HasArt);

    private sealed record DungeonTargetDto(
        [property: JsonPropertyName("kind")] string? Kind,
        [property: JsonPropertyName("theme_id")] string? ThemeId,
        [property: JsonPropertyName("floors")] int Floors);

    private sealed record FlagDto(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("purpose")] string? Purpose,
        [property: JsonPropertyName("detail")] string? Detail);

    private sealed record RewardDto(
        [property: JsonPropertyName("gold")] int Gold,
        [property: JsonPropertyName("items")] List<InventoryItemDto>? Items);

    private sealed record SideQuestDto(
        [property: JsonPropertyName("id")] string? Id,
        [property: JsonPropertyName("title")] string? Title,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("giver")] string? Giver,
        [property: JsonPropertyName("dungeon")] DungeonTargetDto? Dungeon,
        [property: JsonPropertyName("flags")] List<FlagDto>? Flags,
        [property: JsonPropertyName("reward")] RewardDto? Reward);

    private sealed record ChapterGuidanceDto(
        [property: JsonPropertyName("opening")] string? Opening,
        [property: JsonPropertyName("middle")] string? Middle,
        [property: JsonPropertyName("final")] string? Final);

    private sealed record StubStoryDto(
        [property: JsonPropertyName("opening")] List<string>? Opening,
        [property: JsonPropertyName("middle")] List<string>? Middle,
        [property: JsonPropertyName("final")] List<string>? Final,
        [property: JsonPropertyName("opening_second")] List<string>? OpeningSecond,
        [property: JsonPropertyName("middle_second")] List<string>? MiddleSecond,
        [property: JsonPropertyName("final_second")] List<string>? FinalSecond);

    private sealed record StoryDto(
        [property: JsonPropertyName("campaign_theme")] string? CampaignTheme,
        [property: JsonPropertyName("chapter_guidance")] ChapterGuidanceDto? ChapterGuidance,
        [property: JsonPropertyName("adjectives")] List<string>? Adjectives,
        [property: JsonPropertyName("nouns")] List<string>? Nouns,
        [property: JsonPropertyName("first_names")] List<string>? FirstNames,
        [property: JsonPropertyName("surnames")] List<string>? Surnames,
        [property: JsonPropertyName("flag_name_patterns")] List<string>? FlagNamePatterns,
        [property: JsonPropertyName("flag_details")] List<string>? FlagDetails,
        [property: JsonPropertyName("title_templates")] List<string>? TitleTemplates,
        [property: JsonPropertyName("stub")] StubStoryDto? Stub,
        [property: JsonPropertyName("epilogue_fallback")] string? EpilogueFallback);

    // ═══════════════════════════════════════════════════════════════════
    // Build + validation
    // ═══════════════════════════════════════════════════════════════════

    private static ThemePack Build(ThemePackDto dto, string rootDir, string file)
    {
        if (dto.SchemaVersion != SchemaVersion)
        {
            throw new ArgumentException(
                $"Theme pack '{file}': schema_version must be {SchemaVersion}, got {dto.SchemaVersion}.");
        }

        string id = Req(dto.Id, "id", file);
        RequireSnake(id, "id", file);
        string name = Req(dto.Name, "name", file);
        string version = Req(dto.Version, "version", file);
        string author = Req(dto.Author, "author", file);
        string description = Req(dto.Description, "description", file);

        ArtStyleDef artStyle = new(
            Req(dto.ArtStyle?.Description, "art_style.description", file),
            Req(dto.ArtStyle?.Prefix, "art_style.prefix", file),
            Req(dto.ArtStyle?.Negative, "art_style.negative", file),
            string.IsNullOrWhiteSpace(dto.ArtStyle?.TilesetPrefix) ? null : dto.ArtStyle!.TilesetPrefix!.Trim(),
            string.IsNullOrWhiteSpace(dto.ArtStyle?.SurfaceStyle) ? null : dto.ArtStyle!.SurfaceStyle!.Trim());

        // Town
        TownDef town = BuildTown(dto.Town, file);

        // Races
        List<RaceDto> raceDtos = dto.Races ?? [];
        if (raceDtos.Count == 0) throw Error(file, "races", "at least one race is required");
        List<RaceDef> races = [];
        var raceIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (RaceDto r in raceDtos)
        {
            string rid = Req(r.Id, "races[].id", file);
            RequireSnake(rid, $"race id '{rid}'", file);
            if (!raceIds.Add(rid)) throw Error(file, $"race id '{rid}'", "duplicate race id");
            GrowthDto mods = r.Modifiers ?? throw Error(file, $"race '{rid}'.modifiers", "missing modifiers");
            races.Add(new RaceDef(rid, Req(r.Name, $"race '{rid}'.name", file),
                new ClassGrowth(mods.Str, mods.Vit, mods.Int, mods.Wis, mods.Agi, mods.Luc)));
        }

        // Abilities
        List<AbilityDto> abilityDtos = dto.Abilities ?? [];
        if (abilityDtos.Count == 0) throw Error(file, "abilities", "at least one ability is required");
        List<AbilityDef> abilities = [];
        var abilityIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (AbilityDto a in abilityDtos)
        {
            string aid = Req(a.Id, "abilities[].id", file);
            RequireSnake(aid, $"ability id '{aid}'", file);
            if (!abilityIds.Add(aid)) throw Error(file, $"ability id '{aid}'", "duplicate ability id");
            AbilityKind kind = ParseEnum(a.Kind, AbilityKinds, $"ability '{aid}'.kind", file) == "skill"
                ? AbilityKind.Skill : AbilityKind.Spell;
            AbilityTarget target = ParseEnum(a.Target, AbilityTargets, $"ability '{aid}'.target", file) switch
            {
                "enemy" => AbilityTarget.Enemy,
                "ally" => AbilityTarget.Ally,
                "self" => AbilityTarget.Self,
                "all_enemies" => AbilityTarget.AllEnemies,
                _ => AbilityTarget.AllAllies,
            };
            AbilityEffect effect = ParseEnum(a.Effect, AbilityEffects, $"ability '{aid}'.effect", file) switch
            {
                "damage" => AbilityEffect.Damage,
                "heal" => AbilityEffect.Heal,
                _ => AbilityEffect.Support,
            };
            string? elementRaw = string.IsNullOrWhiteSpace(a.Element) ? null : a.Element;
            if (elementRaw is not null && !Elements.Contains(elementRaw, StringComparer.Ordinal))
            {
                throw Error(file, $"ability '{aid}'.element", $"'{elementRaw}' is not one of {string.Join(",", Elements)}");
            }

            List<StatusApplication>? statuses = null;
            if (a.Statuses is { Count: > 0 })
            {
                statuses = [];
                foreach (StatusDto s in a.Statuses)
                {
                    StatusEffectKind sk = ParseStatus(Req(s.Kind, $"ability '{aid}'.statuses[].kind", file),
                        $"ability '{aid}' status", file);
                    if (s.BaseChance < 0 || s.BaseChance > 1)
                    {
                        throw Error(file, $"ability '{aid}'.statuses[].base_chance",
                            $"must be in [0,1], got {s.BaseChance}");
                    }
                    statuses.Add(new StatusApplication(sk, s.BaseChance));
                }
            }

            if (a.Hits < 1) throw Error(file, $"ability '{aid}'.hits", $"must be >= 1, got {a.Hits}");
            if (a.MinLevel < 1) throw Error(file, $"ability '{aid}'.min_level", $"must be >= 1");
            if (a.TpCost < 0) throw Error(file, $"ability '{aid}'.tp_cost", "must be >= 0");
            abilities.Add(new AbilityDef(
                aid, Req(a.Name, $"ability '{aid}'.name", file), kind, a.MinLevel, a.TpCost,
                target, effect, a.PowerPercent, elementRaw, Math.Max(1, a.Hits),
                a.CritBonusPoints, statuses, a.GrantGuard, a.SelfGuard, a.Cleanse));
        }

        // Classes
        List<ClassDto> classDtos = dto.Classes ?? [];
        if (classDtos.Count == 0) throw Error(file, "classes", "at least one class is required");
        List<ClassDef> classes = [];
        var classIds = new HashSet<string>(StringComparer.Ordinal);
        var classDtosById = new Dictionary<string, ClassDto>(StringComparer.Ordinal);
        foreach (ClassDto c in classDtos)
        {
            string cid = Req(c.Id, "classes[].id", file);
            RequireSnake(cid, $"class id '{cid}'", file);
            if (!classIds.Add(cid)) throw Error(file, $"class id '{cid}'", "duplicate class id");
            classDtosById[cid] = c;
        }

        var abilityById = abilities.ToDictionary(a => a.Id, StringComparer.Ordinal);
        foreach (ClassDto c in classDtos)
        {
            string cid = c.Id!;
            string tier = Req(c.Tier, $"class '{cid}'.tier", file);
            if (tier is not ("base" or "branch" or "elite"))
            {
                throw Error(file, $"class '{cid}'.tier", $"must be base/branch/elite, got '{tier}'");
            }

            string? parentId = string.IsNullOrWhiteSpace(c.ParentId) ? null : c.ParentId;
            if (tier == "base" && parentId is not null)
            {
                throw Error(file, $"class '{cid}'.parent_id", "base classes must not declare a parent");
            }
            if (tier != "base")
            {
                if (parentId is null || !classIds.Contains(parentId))
                {
                    throw Error(file, $"class '{cid}'.parent_id", $"parent '{parentId}' does not exist");
                }
            }

            GrowthDto b = c.Base ?? throw Error(file, $"class '{cid}'.base", "missing base");
            GrowthDto g = c.Growth ?? throw Error(file, $"class '{cid}'.growth", "missing growth");
            if (c.MinLevel < 1) throw Error(file, $"class '{cid}'.min_level", "must be >= 1");
            if (tier == "base" && (c.BaseHp <= 0 || c.BaseTp < 0))
            {
                throw Error(file, $"class '{cid}'.base_hp/base_tp", "base classes need base_hp > 0 and base_tp >= 0");
            }

            List<SkillDef> skills = [];
            var skillIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SkillDto s in c.Skills ?? [])
            {
                string sid = Req(s.Id, $"class '{cid}'.skills[].id", file);
                RequireSnake(sid, $"skill id '{sid}'", file);
                if (!skillIds.Add(sid)) throw Error(file, $"class '{cid}' skill '{sid}'", "duplicate skill id");
                if (!abilityById.TryGetValue(sid, out AbilityDef? ability))
                {
                    throw Error(file, $"class '{cid}' skill '{sid}'", "no matching ability definition");
                }
                if (ability.MinLevel != s.MinLevel || ability.TpCost != s.TpCost)
                {
                    throw Error(file, $"class '{cid}' skill '{sid}'",
                        "ability min_level/tp_cost must match the skill");
                }
                skills.Add(new SkillDef(sid, Req(s.Name, $"class '{cid}' skill '{sid}'.name", file), s.MinLevel, s.TpCost));
            }
            if (skills.Count == 0) throw Error(file, $"class '{cid}'", "at least one skill is required");

            classes.Add(new ClassDef(cid, Req(c.Name, $"class '{cid}'.name", file), tier, parentId,
                c.MinLevel,
                new ClassGrowth(b.Str, b.Vit, b.Int, b.Wis, b.Agi, b.Luc),
                new ClassGrowth(g.Str, g.Vit, g.Int, g.Wis, g.Agi, g.Luc),
                Req(c.Flavor, $"class '{cid}'.flavor", file), skills, c.BaseHp, c.BaseTp));
        }

        var baseClasses = classes.Where(c => c.Tier == "base").ToList();
        if (baseClasses.Count == 0) throw Error(file, "classes", "at least one base class is required");

        // Items
        List<ItemDto> itemDtos = dto.Items ?? [];
        if (itemDtos.Count == 0) throw Error(file, "items", "at least one item is required");
        List<ItemDef> items = [];
        var itemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ItemDto i in itemDtos)
        {
            string iid = Req(i.Id, "items[].id", file);
            RequireSnake(iid, $"item id '{iid}'", file);
            if (!itemIds.Add(iid)) throw Error(file, $"item id '{iid}'", "duplicate item id");
            string type = Req(i.Type, $"item '{iid}'.type", file);
            if (!ItemTypes.Contains(type, StringComparer.Ordinal))
            {
                throw Error(file, $"item '{iid}'.type", $"unknown item type '{type}'");
            }
            if (i.Value < 0) throw Error(file, $"item '{iid}'.value", "value must be >= 0");
            ItemBonus? bonus = null;
            if (i.Bonus is { } b)
            {
                bonus = new ItemBonus(b.Atk, b.Def, b.Str, b.Vit, b.Int, b.Wis, b.Agi, b.Luc);
            }

            // Equipment carries the valid class ids (theme-specific class
            // vocabulary); non-equipment carries none.
            bool isEquipment = type is "weapon" or "shield" or "head" or "armor" or "accessory";
            List<string> itemClasses = [];
            if (isEquipment)
            {
                if (i.Classes is null || i.Classes.Count == 0)
                {
                    throw Error(file, $"item '{iid}'.classes", "equipment must declare at least one valid class");
                }
                var seenClasses = new HashSet<string>(StringComparer.Ordinal);
                foreach (string classId in i.Classes)
                {
                    if (string.IsNullOrWhiteSpace(classId) || !classIds.Contains(classId))
                    {
                        throw Error(file, $"item '{iid}'.classes", $"unknown class id '{classId}'");
                    }
                    if (!seenClasses.Add(classId))
                    {
                        throw Error(file, $"item '{iid}'.classes", $"duplicate class id '{classId}'");
                    }
                    itemClasses.Add(classId);
                }
            }
            else if (i.Classes is { Count: > 0 })
            {
                throw Error(file, $"item '{iid}'.classes", "only equipment items may declare classes");
            }

            items.Add(new ItemDef(iid, Req(i.Name, $"item '{iid}'.name", file),
                Req(i.Tier, $"item '{iid}'.tier", file), type, bonus, i.Value, itemClasses));
        }

        // Consumable effects
        List<ConsumableEffect> consumables = [];
        var consumableItemIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ConsumableEffectDto e in dto.ConsumableEffects ?? [])
        {
            string iid = Req(e.ItemId, "consumable_effects[].item_id", file);
            if (!itemIds.Contains(iid))
            {
                throw Error(file, $"consumable effect '{iid}'", "unknown item id");
            }
            if (!consumableItemIds.Add(iid))
            {
                throw Error(file, $"consumable effect '{iid}'", "duplicate effect row");
            }
            List<StatusEffectKind>? cures = null;
            if (e.CureStatuses is { Count: > 0 })
            {
                cures = [];
                foreach (string s in e.CureStatuses)
                {
                    cures.Add(ParseStatus(s, $"consumable effect '{iid}' cure_statuses", file));
                }
            }
            if (e.HealFlat < 0 || e.HealPercent < 0 || e.RestoreTp < 0)
            {
                throw Error(file, $"consumable effect '{iid}'", "heal/restore values must be >= 0");
            }
            consumables.Add(new ConsumableEffect(iid, e.HealFlat, e.HealPercent, e.RestoreTp, cures, e.GrantsGuard));
        }

        // Blacksmith recipes
        List<RecipeDef> recipes = [];
        var recipeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (RecipeDto r in dto.Recipes ?? [])
        {
            string rid = Req(r.Id, "blacksmith_recipes[].id", file);
            RequireSnake(rid, $"recipe id '{rid}'", file);
            if (!recipeIds.Add(rid)) throw Error(file, $"recipe id '{rid}'", "duplicate recipe id");
            string kind = Req(r.Kind, $"recipe '{rid}'.kind", file);
            if (kind is not ("craft" or "upgrade"))
            {
                throw Error(file, $"recipe '{rid}'.kind", $"must be craft/upgrade, got '{kind}'");
            }
            string output = Req(r.OutputItemId, $"recipe '{rid}'.output_item_id", file);
            if (!itemIds.Contains(output))
            {
                throw Error(file, $"recipe '{rid}'.output_item_id", $"unknown item id '{output}'");
            }
            List<InventoryItem> inputs = [];
            foreach (InventoryItemDto inv in r.Inputs ?? [])
            {
                string inputId = Req(inv.ItemId, $"recipe '{rid}'.inputs[].item_id", file);
                if (!itemIds.Contains(inputId))
                {
                    throw Error(file, $"recipe '{rid}' input", $"unknown item id '{inputId}'");
                }
                if (inv.Qty < 1) throw Error(file, $"recipe '{rid}' input '{inputId}'", "qty must be >= 1");
                inputs.Add(new InventoryItem(inputId, inv.Qty));
            }
            if (inputs.Count == 0) throw Error(file, $"recipe '{rid}'", "at least one input is required");
            if (r.GoldCost < 0 || r.ShardCost < 0)
            {
                throw Error(file, $"recipe '{rid}'", "costs must be >= 0");
            }
            recipes.Add(new RecipeDef(rid, Req(r.Name, $"recipe '{rid}'.name", file), kind, output, inputs, r.GoldCost, r.ShardCost));
        }

        // Bestiary + art-key map
        List<BestiaryDto> bestiaryDtos = dto.Bestiary ?? [];
        if (bestiaryDtos.Count == 0) throw Error(file, "bestiary", "at least one bestiary entry is required");
        List<BestiaryEntry> bestiary = [];
        var speciesIds = new HashSet<string>(StringComparer.Ordinal);
        var speciesArtKey = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (BestiaryDto b in bestiaryDtos)
        {
            string sid = Req(b.Id, "bestiary[].id", file);
            RequireSnake(sid, $"bestiary species id '{sid}'", file);
            if (!speciesIds.Add(sid)) throw Error(file, $"bestiary species id '{sid}'", "duplicate species id");
            string artKey = Req(b.ArtKey, $"bestiary '{sid}'.art_key", file);
            RequireSnake(artKey, $"bestiary '{sid}' art_key '{artKey}'", file);
            speciesArtKey[sid] = artKey;
            bestiary.Add(new BestiaryEntry(sid, Req(b.Name, $"bestiary '{sid}'.name", file), artKey));
        }

        // Dungeon themes (ordered; arbitrary count)
        List<ThemeDto> themeDtos = dto.DungeonThemes ?? [];
        if (themeDtos.Count == 0) throw Error(file, "dungeon_themes", "at least one dungeon theme is required");
        List<ThemeDef> themes = [];
        var themeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (ThemeDto t in themeDtos)
        {
            string tid = Req(t.Id, "dungeon_themes[].id", file);
            RequireSnake(tid, $"theme id '{tid}'", file);
            if (!themeIds.Add(tid)) throw Error(file, $"theme id '{tid}'", "duplicate theme id");

            string hook = Req(t.ElementalHook, $"theme '{tid}'.elemental_hook", file);
            RequireSnake(hook, $"theme '{tid}' elemental_hook '{hook}'", file);

            List<TilesetDto> tilesetDtos = t.Tilesets ?? [];
            if (tilesetDtos.Count == 0)
            {
                throw Error(file, $"theme '{tid}'.tilesets", "at least one tileset is required");
            }
            if (tilesetDtos.Count > 36)
            {
                throw Error(file, $"theme '{tid}'.tilesets", $"at most 36 tilesets are supported, got {tilesetDtos.Count}");
            }
            List<TilesetDef> tilesets = [];
            var tilesetIds = new HashSet<string>(StringComparer.Ordinal);
            bool singleTileset = tilesetDtos.Count == 1;
            foreach (TilesetDto ts in tilesetDtos)
            {
                string tsid = Req(ts.Id, $"theme '{tid}'.tilesets[].id", file);
                RequireSnake(tsid, $"theme '{tid}' tileset id '{tsid}'", file);
                if (!tilesetIds.Add(tsid)) throw Error(file, $"theme '{tid}' tileset id '{tsid}'", "duplicate tileset id");
                if (!string.IsNullOrWhiteSpace(ts.Art))
                {
                    throw Error(file, $"theme '{tid}' tileset '{tsid}'.art",
                        "2x2 tileset atlases are no longer supported; declare individual walls/floors/ceilings/doors textures");
                }
                if (ts.Weight < 1) throw Error(file, $"theme '{tid}' tileset '{tsid}'.weight", "must be >= 1");
                string fieldBase = $"theme '{tid}' tileset '{tsid}'";
                IReadOnlyList<string>? walls = ParseTilesetTextureList(ts.Walls, "wall", "walls", tid, tsid, singleTileset, fieldBase, file);
                IReadOnlyList<string>? floors = ParseTilesetTextureList(ts.Floors, "floor", "floors", tid, tsid, singleTileset, fieldBase, file);
                IReadOnlyList<string>? ceilings = ParseTilesetTextureList(ts.Ceilings, "ceiling", "ceilings", tid, tsid, singleTileset, fieldBase, file);
                IReadOnlyList<string>? doors = ParseTilesetTextureList(ts.Doors, "door", "doors", tid, tsid, singleTileset, fieldBase, file);
                SurfaceMaterialsDef? surfaceMaterials = null;
                if (ts.SurfaceMaterials is { } sm)
                {
                    surfaceMaterials = new SurfaceMaterialsDef(
                        Req(sm.Wall, $"theme '{tid}' tileset '{tsid}'.surface_materials.wall", file),
                        Req(sm.Floor, $"theme '{tid}' tileset '{tsid}'.surface_materials.floor", file),
                        Req(sm.Ceiling, $"theme '{tid}' tileset '{tsid}'.surface_materials.ceiling", file));
                }
                tilesets.Add(new TilesetDef(
                    tsid,
                    Req(ts.Name, $"theme '{tid}' tileset '{tsid}'.name", file),
                    Req(ts.Description, $"theme '{tid}' tileset '{tsid}'.description", file),
                    ts.Weight,
                    walls,
                    floors,
                    ceilings,
                    doors,
                    surfaceMaterials));
            }

            List<string> itemPool = t.ItemPool ?? [];
            if (itemPool.Count == 0) throw Error(file, $"theme '{tid}'.item_pool", "must not be empty");
            foreach (string itemId in itemPool)
            {
                if (!itemIds.Contains(itemId))
                {
                    throw Error(file, $"theme '{tid}' item_pool", $"unknown item id '{itemId}'");
                }
            }

            List<List<string>> gearPools = [];
            List<List<string>> rawGear = t.GearPools ?? [];
            if (rawGear.Count != 3)
            {
                throw Error(file, $"theme '{tid}'.gear_pools", $"expected 3 band lists, got {rawGear.Count}");
            }
            foreach (List<string> band in rawGear)
            {
                foreach (string itemId in band)
                {
                    if (!itemIds.Contains(itemId))
                    {
                        throw Error(file, $"theme '{tid}' gear_pools", $"unknown item id '{itemId}'");
                    }
                }
                gearPools.Add([.. band]);
            }

            List<BandDto> bandDtos = t.Bands ?? [];
            if (bandDtos.Count != 3)
            {
                throw Error(file, $"theme '{tid}'.bands", $"expected 3 level bands, got {bandDtos.Count}");
            }
            List<ThemeBand> bands = [];
            var partyIds = new HashSet<string>(StringComparer.Ordinal);
            for (int bandIndex = 0; bandIndex < 3; bandIndex++)
            {
                BandDto b = bandDtos[bandIndex];
                if (b.LevelBandIndex != bandIndex)
                {
                    throw Error(file, $"theme '{tid}'.bands[{bandIndex}].level_band_index",
                        $"expected {bandIndex}, got {b.LevelBandIndex}");
                }
                List<PartyDto> partyDtos = b.Parties ?? [];
                if (partyDtos.Count == 0) throw Error(file, $"theme '{tid}' band {bandIndex}", "no parties");
                List<PartyDef> parties = [];
                foreach (PartyDto p in partyDtos)
                {
                    string pid = Req(p.Id, $"theme '{tid}' parties[].id", file);
                    RequireSnake(pid, $"party id '{pid}'", file);
                    if (!partyIds.Add(pid)) throw Error(file, $"party id '{pid}'", "duplicate party id");
                    List<string> species = p.Species ?? [];
                    if (species.Count == 0) throw Error(file, $"party '{pid}'.species", "must not be empty");
                    foreach (string s in species)
                    {
                        if (!speciesIds.Contains(s))
                        {
                            throw Error(file, $"party '{pid}'", $"unknown species id '{s}' (not in bestiary)");
                        }
                    }
                    if (p.MinSize < 1 || p.MaxSize < p.MinSize || p.MaxSize > 4)
                    {
                        throw Error(file, $"party '{pid}'",
                            $"size range must satisfy 1 <= min <= max <= 4, got {p.MinSize}..{p.MaxSize}");
                    }
                    parties.Add(new PartyDef(pid, Req(p.Name, $"party '{pid}'.name", file), p.MinSize, p.MaxSize, species));
                }
                bands.Add(new ThemeBand(bandIndex, parties));
            }

            List<string> fragments = t.NameFragments ?? [];
            if (fragments.Count == 0) throw Error(file, $"theme '{tid}'.name_fragments", "must not be empty");
            string? family = string.IsNullOrWhiteSpace(t.Family) ? null : t.Family;
            if (family is not null) RequireSnake(family, $"theme '{tid}' family '{family}'", file);

            // Optional impassable-floor hazards: water / sewage / pit /
            // lava / mire / void (or omitted = none, preserving legacy floor
            // output byte-for-byte).
            List<TileCode> impassableFloors = [];
            foreach (string rawHazard in t.ImpassableFloors ?? [])
            {
                if (!TileRules.TryParseImpassableFloor(rawHazard, out TileCode hazard))
                {
                    throw Error(file, $"theme '{tid}'.impassable_floors",
                        $"unknown impassable floor '{rawHazard}' (expected water, sewage, pit, lava, mire or void)");
                }
                if (!impassableFloors.Contains(hazard))
                {
                    impassableFloors.Add(hazard);
                }
            }

            themes.Add(new ThemeDef(
                tid,
                Req(t.DisplayName, $"theme '{tid}'.display_name", file),
                hook,
                fragments,
                itemPool,
                gearPools,
                bands,
                tilesets,
                family,
                Req(t.StoryRole, $"theme '{tid}'.story_role", file),
                Req(t.Description, $"theme '{tid}'.description", file),
                impassableFloors.Count == 0 ? null : impassableFloors));
        }

        // Bosses
        List<BossDef> bosses = [];
        var bossIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (BossDto b in dto.Bosses ?? [])
        {
            string bid = Req(b.Id, "bosses[].id", file);
            RequireSnake(bid, $"boss id '{bid}'", file);
            if (!bossIds.Add(bid)) throw Error(file, $"boss id '{bid}'", "duplicate boss id");
            string themeId = Req(b.ThemeId, $"boss '{bid}'.theme_id", file);
            if (!themeIds.Contains(themeId)) throw Error(file, $"boss '{bid}'.theme_id", $"unknown theme '{themeId}'");
            List<string> minions = b.MinionSpecies ?? [];
            foreach (string s in minions)
            {
                if (!speciesIds.Contains(s)) throw Error(file, $"boss '{bid}' minion", $"unknown species '{s}'");
            }
            if (minions.Count > 0)
            {
                if (b.MinionCountMin < 1 || b.MinionCountMax < b.MinionCountMin || b.MinionCountMax > 4)
                {
                    throw Error(file, $"boss '{bid}'", "minion count range must satisfy 1 <= min <= max <= 4");
                }
            }
            List<string> loot = b.LootItemIds ?? [];
            foreach (string itemId in loot)
            {
                if (!itemIds.Contains(itemId)) throw Error(file, $"boss '{bid}' loot", $"unknown item id '{itemId}'");
            }
            if (b.LootShards < 0) throw Error(file, $"boss '{bid}'.loot_shards", "must be >= 0");
            string artKey = string.IsNullOrWhiteSpace(b.ArtKey) ? bid : b.ArtKey;
            RequireSnake(artKey, $"boss '{bid}' art_key '{artKey}'", file);
            bosses.Add(new BossDef(bid, Req(b.Name, $"boss '{bid}'.name", file), themeId, minions,
                b.MinionCountMin, b.MinionCountMax, null, loot, b.LootShards, artKey,
                Req(b.Description, $"boss '{bid}'.description", file)));
        }
        if (bosses.Count == 0) throw Error(file, "bosses", "at least one boss is required");
        foreach (ThemeDef t in themes)
        {
            if (!bosses.Any(b => b.ThemeId == t.Id))
            {
                throw Error(file, $"theme '{t.Id}'", "each theme needs at least one boss");
            }
        }

        // NPCs
        List<NpcDef> npcs = [];
        var npcIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (NpcDto n in dto.Npcs ?? [])
        {
            string nid = Req(n.Id, "npcs[].id", file);
            RequireSnake(nid, $"npc id '{nid}'", file);
            if (!npcIds.Add(nid)) throw Error(file, $"npc id '{nid}'", "duplicate npc id");
            List<string> lines = n.CannedLines ?? [];
            if (lines.Count == 0) throw Error(file, $"npc '{nid}'.canned_lines", "must not be empty");
            npcs.Add(new NpcDef(nid, Req(n.Name, $"npc '{nid}'.name", file),
                Req(n.Role, $"npc '{nid}'.role", file), Req(n.Location, $"npc '{nid}'.location", file),
                Req(n.ToneHint, $"npc '{nid}'.tone_hint", file), Req(n.Persona, $"npc '{nid}'.persona", file),
                lines, Req(n.ThinkingFlavor, $"npc '{nid}'.thinking_flavor", file)));
        }
        foreach (string required in RequiredNpcIds)
        {
            if (!npcIds.Contains(required)) throw Error(file, "npcs", $"missing required NPC id '{required}'");
        }

        // Castles
        List<CastleVariant> castles = [];
        var castleIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (CastleDto c in dto.Castles ?? [])
        {
            string cid = Req(c.Id, "castles[].id", file);
            RequireSnake(cid, $"castle id '{cid}'", file);
            if (!castleIds.Add(cid)) throw Error(file, $"castle id '{cid}'", "duplicate castle id");
            castles.Add(new CastleVariant(cid, Req(c.DisplayName, $"castle '{cid}'.display_name", file),
                Req(c.Tone, $"castle '{cid}'.tone", file), c.HasArt));
        }
        if (!castles.Any(c => c.HasArt)) throw Error(file, "castles", "at least one castle must have art");
        var castleArtIds = castles.Where(c => c.HasArt).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);

        // Side quests
        List<SideQuestDef> sideQuests = [];
        var sideIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (SideQuestDto s in dto.SideQuests ?? [])
        {
            string qid = Req(s.Id, "side_quests[].id", file);
            if (!sideIds.Add(qid)) throw Error(file, $"side quest id '{qid}'", "duplicate side quest id");
            string giver = Req(s.Giver, $"side quest '{qid}'.giver", file);
            if (!npcIds.Contains(giver)) throw Error(file, $"side quest '{qid}'.giver", $"unknown npc id '{giver}'");

            DungeonTargetDto target = s.Dungeon ?? throw Error(file, $"side quest '{qid}'.dungeon", "missing dungeon");
            SideQuestDungeonTarget dungeonTarget;
            string targetKind = Req(target.Kind, $"side quest '{qid}'.dungeon.kind", file);
            if (targetKind == "existing_quest1")
            {
                dungeonTarget = new SideQuestDungeonTarget.ExistingQuest1();
            }
            else if (targetKind == "inline")
            {
                string themeId = Req(target.ThemeId, $"side quest '{qid}'.dungeon.theme_id", file);
                if (!themeIds.Contains(themeId))
                {
                    throw Error(file, $"side quest '{qid}'.dungeon.theme_id", $"unknown theme '{themeId}'");
                }
                if (target.Floors < 1 || target.Floors > 4)
                {
                    throw Error(file, $"side quest '{qid}'.dungeon.floors", $"must be 1..4, got {target.Floors}");
                }
                dungeonTarget = new SideQuestDungeonTarget.InlineDungeon(themeId, target.Floors);
            }
            else
            {
                throw Error(file, $"side quest '{qid}'.dungeon.kind",
                    $"must be existing_quest1 or inline, got '{targetKind}'");
            }

            List<FlagDecl> flags = [];
            var flagNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (FlagDto f in s.Flags ?? [])
            {
                string flagName = Req(f.Name, $"side quest '{qid}' flag.name", file);
                RequireSnake(flagName, $"side quest '{qid}' flag name '{flagName}'", file);
                if (!flagNames.Add(flagName)) throw Error(file, $"side quest '{qid}' flag '{flagName}'", "duplicate flag name");
                string purposeRaw = Req(f.Purpose, $"side quest '{qid}' flag '{flagName}'.purpose", file);
                FlagPurpose purpose = purposeRaw switch
                {
                    "chest" => FlagPurpose.Chest,
                    "door" => FlagPurpose.Door,
                    "teleport" => FlagPurpose.Teleport,
                    "monster" => FlagPurpose.Monster,
                    _ => throw Error(file, $"side quest '{qid}' flag '{flagName}'.purpose",
                        $"unknown purpose '{purposeRaw}'"),
                };
                flags.Add(new FlagDecl(flagName, purpose, Req(f.Detail, $"side quest '{qid}' flag '{flagName}'.detail", file)));
            }
            if (flags.Count is < 1 or > 4)
            {
                throw Error(file, $"side quest '{qid}'.flags", $"expected 1..4 flags, got {flags.Count}");
            }

            RewardDto rewardDto = s.Reward ?? throw Error(file, $"side quest '{qid}'.reward", "missing reward");
            if (rewardDto.Gold < 0) throw Error(file, $"side quest '{qid}'.reward.gold", "must be >= 0");
            List<InventoryItem> rewardItems = [];
            foreach (InventoryItemDto inv in rewardDto.Items ?? [])
            {
                string itemId = Req(inv.ItemId, $"side quest '{qid}' reward item", file);
                if (!itemIds.Contains(itemId))
                {
                    throw Error(file, $"side quest '{qid}' reward", $"unknown item id '{itemId}'");
                }
                if (inv.Qty < 1) throw Error(file, $"side quest '{qid}' reward item '{itemId}'", "qty must be >= 1");
                rewardItems.Add(new InventoryItem(itemId, inv.Qty));
            }

            sideQuests.Add(new SideQuestDef(qid, Req(s.Title, $"side quest '{qid}'.title", file),
                Req(s.Description, $"side quest '{qid}'.description", file), giver,
                dungeonTarget, flags, new QuestReward(rewardDto.Gold, rewardItems)));
        }

        // Story
        StoryPackDef story = BuildStory(dto.Story, file);

        // Art path validation for town + derived paths is done later by planner;
        // validate explicit paths we accept from the JSON.
        foreach (TownLocationDef loc in town.Locations)
        {
            ValidateAssetPath(loc.Art, $"town location '{loc.Role}'", file);
        }

        // Build asset indexes (matches original MonsterArtMap ordering rules).
        var artKeyBySpecies = speciesArtKey;
        var artKeysByTheme = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var allArtKeys = new List<string>();
        foreach (ThemeDef theme in themes)
        {
            var keys = new List<string>();
            foreach (ThemeBand band in theme.Bands)
            {
                foreach (PartyDef party in band.Parties)
                {
                    foreach (string species in party.Species)
                    {
                        string key = artKeyBySpecies[species];
                        if (!keys.Contains(key)) keys.Add(key);
                    }
                }
            }
            artKeysByTheme[theme.Id] = keys;
            foreach (string key in keys)
            {
                if (!allArtKeys.Contains(key)) allArtKeys.Add(key);
            }
        }

        return new ThemePack
        {
            RootDir = rootDir,
            Id = id,
            Name = name,
            Version = version,
            Author = author,
            Description = description,
            ArtStyle = artStyle,
            Town = town,
            Races = races,
            Classes = classes,
            Abilities = abilities,
            Items = items,
            ConsumableEffects = consumables,
            Recipes = recipes,
            DungeonThemes = themes,
            Bestiary = bestiary,
            Bosses = bosses,
            Npcs = npcs,
            Castles = castles,
            SideQuests = sideQuests,
            Story = story,
            ThemesById = themes.ToDictionary(t => t.Id, StringComparer.Ordinal),
            RacesById = races.ToDictionary(r => r.Id, StringComparer.Ordinal),
            ClassesById = classes.ToDictionary(c => c.Id, StringComparer.Ordinal),
            AbilitiesById = abilities.ToDictionary(a => a.Id, StringComparer.Ordinal),
            ItemsById = items.ToDictionary(i => i.Id, StringComparer.Ordinal),
            ConsumableEffectsById = consumables.ToDictionary(c => c.ItemId, StringComparer.Ordinal),
            RecipesById = recipes.ToDictionary(r => r.Id, StringComparer.Ordinal),
            BossesById = bosses.ToDictionary(b => b.Id, StringComparer.Ordinal),
            NpcsById = npcs.ToDictionary(n => n.Id, StringComparer.Ordinal),
            CastlesById = castles.ToDictionary(c => c.Id, StringComparer.Ordinal),
            BestiaryById = bestiary.ToDictionary(b => b.Id, StringComparer.Ordinal),
            MonsterArtKeyBySpecies = artKeyBySpecies,
            ArtKeysByTheme = artKeysByTheme,
            AllMonsterArtKeys = allArtKeys,
        };
    }

    private static TownDef BuildTown(TownDto? townDto, string file)
    {
        TownDto town = townDto ?? throw Error(file, "town", "missing town");
        string townName = Req(town.Name, "town.name", file);
        string tagline = Req(town.Tagline, "town.tagline", file);
        List<TownLocationDto> locDtos = town.Locations ?? [];
        var locations = new List<TownLocationDef>();
        var roles = new HashSet<string>(StringComparer.Ordinal);
        foreach (TownLocationDto l in locDtos)
        {
            string role = Req(l.Role, "town.locations[].role", file);
            if (!RequiredTownRoles.Contains(role, StringComparer.Ordinal))
            {
                throw Error(file, $"town location role '{role}'",
                    $"unknown role (expected one of {string.Join(",", RequiredTownRoles)})");
            }
            if (!roles.Add(role)) throw Error(file, $"town location role '{role}'", "duplicate role");
            locations.Add(new TownLocationDef(role,
                Req(l.Label, $"town location '{role}'.label", file),
                Req(l.Flavor, $"town location '{role}'.flavor", file),
                Req(l.Art, $"town location '{role}'.art", file)));
        }
        foreach (string required in RequiredTownRoles)
        {
            if (!roles.Contains(required)) throw Error(file, "town.locations", $"missing location role '{required}'");
        }

        // Sort into canonical hub order regardless of JSON order.
        var ordered = RequiredTownRoles.Select(r => locations.First(l => l.Role == r)).ToArray();
        return new TownDef(townName, tagline, ordered);
    }

    private static StoryPackDef BuildStory(StoryDto? storyDto, string file)
    {
        StoryDto s = storyDto ?? throw Error(file, "story", "missing story");
        ChapterGuidanceDto g = s.ChapterGuidance ?? throw Error(file, "story.chapter_guidance", "missing");
        StubStoryDto stubDto = s.Stub ?? throw Error(file, "story.stub", "missing");
        StubStoryDef stub = new(
            ReqList(stubDto.Opening, "story.stub.opening", file),
            ReqList(stubDto.Middle, "story.stub.middle", file),
            ReqList(stubDto.Final, "story.stub.final", file),
            ReqList(stubDto.OpeningSecond, "story.stub.opening_second", file),
            ReqList(stubDto.MiddleSecond, "story.stub.middle_second", file),
            ReqList(stubDto.FinalSecond, "story.stub.final_second", file));
        return new StoryPackDef(
            Req(s.CampaignTheme, "story.campaign_theme", file),
            new ChapterGuidanceDef(
                Req(g.Opening, "story.chapter_guidance.opening", file),
                Req(g.Middle, "story.chapter_guidance.middle", file),
                Req(g.Final, "story.chapter_guidance.final", file)),
            ReqList(s.Adjectives, "story.adjectives", file),
            ReqList(s.Nouns, "story.nouns", file),
            ReqList(s.FirstNames, "story.first_names", file),
            ReqList(s.Surnames, "story.surnames", file),
            ReqList(s.FlagNamePatterns, "story.flag_name_patterns", file),
            ReqList(s.FlagDetails, "story.flag_details", file),
            ReqList(s.TitleTemplates, "story.title_templates", file),
            stub,
            Req(s.EpilogueFallback, "story.epilogue_fallback", file));
    }

    /// <summary>
    /// Parses one tileset surface list from the manifest. Accepts:
    /// null/missing → null (default single variant), an integer count ≥ 1 →
    /// default-convention <c>_{01..N}</c> paths, a single path string, or an
    /// array of explicit path strings.
    /// </summary>
    private static IReadOnlyList<string>? ParseTilesetTextureList(
        JsonElement? node,
        string role,
        string property,
        string themeId,
        string tilesetId,
        bool singleTileset,
        string fieldBase,
        string file)
    {
        if (node is null)
        {
            return null;
        }
        JsonElement value = node.Value;
        if (value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return null;
        }

        string field = $"{fieldBase}.{property}";
        var paths = new List<string>();
        if (value.ValueKind == JsonValueKind.Number)
        {
            if (!value.TryGetInt32(out int count) || count < 1 || count > 32)
            {
                throw Error(file, field, "texture count must be an integer between 1 and 32");
            }
            for (int i = 1; i <= count; i++)
            {
                paths.Add(DungeonTilesets.DefaultTexturePath(themeId, tilesetId, singleTileset, role, i));
            }
        }
        else if (value.ValueKind == JsonValueKind.String)
        {
            string path = AddTilesetTexturePath(value.GetString(), field, file);
            paths.Add(path);
        }
        else if (value.ValueKind == JsonValueKind.Array)
        {
            if (value.GetArrayLength() == 0)
            {
                throw Error(file, field, "must not be empty");
            }
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String)
                {
                    throw Error(file, field, "must be an array of asset path strings");
                }
                paths.Add(AddTilesetTexturePath(item.GetString(), field, file));
            }
        }
        else
        {
            throw Error(file, field, "must be a texture count (integer) or an array of asset paths");
        }

        if (paths.Distinct(StringComparer.Ordinal).Count() != paths.Count)
        {
            throw Error(file, field, "duplicate texture path");
        }
        return paths;
    }

    private static string AddTilesetTexturePath(string? path, string field, string file)
    {
        ValidateAssetPath(path, field, file);
        if (!path!.EndsWith(".png", StringComparison.Ordinal))
        {
            throw Error(file, field, $"texture path '{path}' must be a .png file");
        }
        return path;
    }

    private static string Req(string? value, string field, string file)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw Error(file, field, "must be a non-empty string");
        }
        return value;
    }

    private static List<string> ReqList(List<string>? values, string field, string file)
    {
        if (values is null || values.Count == 0 || values.Any(string.IsNullOrWhiteSpace))
        {
            throw Error(file, field, "must be a non-empty array of non-empty strings");
        }
        return values;
    }

    private static string ParseEnum(string? raw, string[] allowed, string field, string file)
    {
        string value = Req(raw, field, file);
        if (!allowed.Contains(value, StringComparer.Ordinal))
        {
            throw Error(file, field, $"'{value}' is not one of {string.Join(",", allowed)}");
        }
        return value;
    }

    private static StatusEffectKind ParseStatus(string raw, string field, string file) => raw switch
    {
        "stun" => StatusEffectKind.Stun,
        "freeze" => StatusEffectKind.Freeze,
        "burn" => StatusEffectKind.Burn,
        "poison" => StatusEffectKind.Poison,
        "curse" => StatusEffectKind.Curse,
        _ => throw Error(file, field, $"unknown status kind '{raw}' (expected one of {string.Join(",", StatusKinds)})"),
    };

    internal static void RequireSnake(string value, string field, string file)
    {
        if (!SnakeStemPattern.IsMatch(value))
        {
            throw Error(file, field, $"must be snake_case (^[a-z0-9]+(?:_[a-z0-9]+)*$), got '{value}'");
        }
    }

    internal static void ValidateAssetPath(string? path, string field, string file)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw Error(file, field, "asset path must not be empty");
        }
        if (path.Contains('\\') || path.StartsWith('/'))
        {
            throw Error(file, field, $"asset path '{path}' must be relative with forward slashes");
        }
        int dot = path.IndexOf('.');
        if (dot <= 0 || path.IndexOf('.', dot + 1) >= 0)
        {
            throw Error(file, field, $"asset path '{path}' must have exactly one extension");
        }
        string stem = path[..dot];
        foreach (string segment in stem.Split('/'))
        {
            if (!SnakeStemPattern.IsMatch(segment))
            {
                throw Error(file, field, $"asset path '{path}' segments must be snake_case");
            }
        }
    }

    private static ArgumentException Error(string file, string field, string detail) =>
        new($"Theme pack '{file}': {field}: {detail}.");
}
