using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Story;

namespace LlmRpg.Core.Themes;

/// <summary>One required asset slot in a theme pack.</summary>
public record ThemeAssetSpec(
    string Kind,
    string Category,
    string Path,
    string Format,
    int Width,
    int Height,
    bool RequiresAlpha,
    string Subject,
    string Prompt,
    string? DerivedFrom = null,
    string? SurfaceRole = null);

/// <summary>
/// One reusable piece sliced from the 512×512 <c>ui/card_border.png</c> source.
/// Coordinates are in the 512×512 source space; the slicer scales them if the
/// generated border has different dimensions.
/// </summary>
public record CardBorderPiece(string Path, string Role, int X, int Y, int Width, int Height);

/// <summary>
/// Derives the complete required-asset list of a theme pack from its data:
/// UI border + derived pieces + class backdrops, dungeon tilesets + theme
/// impassable-floor textures + decor/audio, monster/boss battle art,
/// NPC/character/occupant portraits, castle packs, town backdrop/location
/// art. Also converts the manifest-covered subset to an
/// <see cref="AssetManifest"/> for validation/compatibility.
/// </summary>
public static class ThemeAssetPlanner
{
    public const int DecorCount = 3;
    public const int ImageSize = 512;
    public const int BackdropWidth = 1024;
    public const int BackdropHeight = 576;
    public const int LocationWidth = 640;
    public const int LocationHeight = 360;

    public const string CardBorderSourcePath = "ui/card_border.png";
    public const int CardBorderSourceSize = 512;

    /// <summary>The nine pieces derived deterministically from <see cref="CardBorderSourcePath"/>.</summary>
    public static IReadOnlyList<CardBorderPiece> CardBorderPieces { get; } =
    [
        new("ui/card_border/top_left.png", "corner_tl", 0, 0, 128, 128),
        new("ui/card_border/top_right.png", "corner_tr", 384, 0, 128, 128),
        new("ui/card_border/bottom_left.png", "corner_bl", 0, 384, 128, 128),
        new("ui/card_border/bottom_right.png", "corner_br", 384, 384, 128, 128),
        new("ui/card_border/edge_top.png", "edge_top", 136, 0, 80, 128),
        new("ui/card_border/edge_bottom.png", "edge_bottom", 136, 384, 80, 128),
        new("ui/card_border/edge_left.png", "edge_left", 0, 272, 128, 80),
        new("ui/card_border/edge_right.png", "edge_right", 384, 272, 128, 80),
        new("ui/card_border/top_flourish.png", "top_flourish", 176, 0, 160, 96),
    ];

    /// <summary>Finds the crop definition for a derived border-piece path.</summary>
    public static bool TryGetCardBorderPiece(string path, out CardBorderPiece? piece)
    {
        foreach (CardBorderPiece candidate in CardBorderPieces)
        {
            if (string.Equals(candidate.Path, path, StringComparison.Ordinal))
            {
                piece = candidate;
                return true;
            }
        }

        piece = null;
        return false;
    }

    /// <summary>Enumerates every asset slot a pack needs, in deterministic order.</summary>
    public static IReadOnlyList<ThemeAssetSpec> Enumerate(ThemePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        var list = new List<ThemeAssetSpec>();
        string prefix = pack.ArtStyle.Prefix.Trim();
        string negative = pack.ArtStyle.Negative.Trim();

        string artStyle = pack.ArtStyle.Description.Trim();
        // The generic negative says "no frame." — that must not be appended to
        // the border frame itself (it would fight the requested frame art).
        string negativeForBorder = System.Text.RegularExpressions.Regex.Replace(
            negative, @"\bno frame\b[.,]?", string.Empty,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim().TrimEnd(',', ';', ' ');
        string negativeForBackdrop = $"{negative} no people, no humans, no characters, no figures, no portraits, no creatures, no silhouettes.".Trim();
        string Prompt(string subject, string? negativeOverride = null, bool transparent = false)
        {
            string basePrompt = $"{prefix} {subject}. Art style: {artStyle} {(negativeOverride ?? negative)}".Trim();
            // Official Qwen-Image-2.1 alpha-channel prompt format.
            return transparent
                ? $"This is an RGBA image with transparency. {basePrompt} The image has alpha channel and the background is transparent."
                : basePrompt;
        }

        // ── UI (border + derived slices + class backdrops) ──
        list.Add(new("ui_card_border", "ui", CardBorderSourcePath, "png", ImageSize, ImageSize, true,
            $"{pack.Name} card border frame (ornate frame with transparent center)",
            Prompt(
                "an ornate fantasy RPG card border frame, richly decorated edges, completely empty center, frame only with no character or illustration inside, no background scenery, no text, no watermark. The straight middle section of each of the four edges must be a uniform, repeating border strip that tiles seamlessly when repeated along that side — consistent thickness, periodic ornament and matching pattern at both ends of every non-corner edge segment so tiled edge pieces join without visible seams. Keep unique flourishes in the four corners and the top-center only",
                negativeForBorder,
                transparent: true)));
        foreach (CardBorderPiece piece in CardBorderPieces)
        {
            string pieceName = Path.GetFileNameWithoutExtension(piece.Path).Replace('_', ' ');
            list.Add(new("ui_card_border_piece", "ui", piece.Path, "png", piece.Width, piece.Height, true,
                $"{pack.Name} card border piece: {pieceName}",
                $"Derived by slicing {CardBorderSourcePath} at ({piece.X}, {piece.Y}, {piece.Width}, {piece.Height}).",
                DerivedFrom: CardBorderSourcePath));
        }

        foreach (ClassDef baseClass in pack.Classes.Where(c => c.Tier == "base"))
        {
            list.Add(new("ui_class_backdrop", "ui", $"ui/class_backdrops/{baseClass.Id}.png", "png",
                ImageSize, ImageSize, false,
                $"{pack.Name} class backdrop: {baseClass.Name}",
                Prompt(
                    $"an EMPTY environment background plate for a {baseClass.Name}-themed region of {pack.Town.Name}: a deserted fantasy landscape and architecture scene, completely uninhabited, showing ONLY scenery, sky, buildings and terrain. No people, no humans, no characters, no figures, no portraits, no creatures, no silhouettes, no text — nobody is present anywhere in the frame",
                    negativeForBackdrop)));
        }

        // Title-screen backdrop (the TitleScene full-window art slot — the
        // virtual-canvas 16:9 size; absent → the gradient placeholder, rule 9).
        list.Add(new("ui_title_backdrop", "ui", "ui/title_backdrop.png", "png",
            BackdropWidth, BackdropHeight, false,
            $"{pack.Name} title screen backdrop",
            Prompt($"a grand wide title-screen key-art backdrop of the realm of {pack.Town.Name} ({pack.Town.Tagline}) — monumental fantasy architecture under a dramatic sky, heroic atmosphere, atmospheric environment art, no characters, no text")));

        // ── Dungeon themes: individual surface textures, hazards, decor, audio ──
        // Surface prompts are short, positive, material-only descriptions with a
        // separate neutral surface style: Krea reads natural language literally,
        // so scene nouns, lighting words and negation lists in the positive prompt
        // produce rooms/torches/perspective instead of tileable materials.
        string surfaceStyle = string.IsNullOrWhiteSpace(pack.ArtStyle.SurfaceStyle)
            ? "Hand-painted fantasy game material texture, broad opaque brushwork, matte finish, even mid-tone values."
            : pack.ArtStyle.SurfaceStyle!.Trim();
        string SurfacePrompt(string subject) => $"Subject: {subject}\n\nStyle: {surfaceStyle}";
        string DefaultMaterial(string role) => role switch
        {
            "wall" => "flat masonry of rough-hewn grey ashlar blocks in staggered horizontal courses with recessed dark mortar, chipped corners and fine surface pitting",
            "floor" => "worn grey flagstone paving of varied stone slabs with dark grit in the joints, chipped corners and hairline cracks",
            _ => "heavy grey stone slab paneling in a simple square coffered grid with dark seams, shallow pitting and pale salt bloom",
        };
        string SurfaceView(string role) => role switch
        {
            "wall" => "Straight-on orthographic view, camera perpendicular to the surface; the material fills the entire square frame edge to edge and the pattern continues past all four edges. Soft diffuse shadowless frontal light, even mid-tone exposure from corner to corner.",
            "floor" => "Orthographic overhead view, camera directly above and perpendicular to the surface; the material fills the entire square frame edge to edge and the pattern continues past all four edges. Soft diffuse shadowless overhead light, even mid-tone exposure from corner to corner.",
            _ => "Straight-on orthographic view, camera perpendicular to the surface; the material fills the entire square frame edge to edge and the pattern continues past all four edges. Soft diffuse shadowless light, even mid-tone exposure from corner to corner.",
        };

        foreach (ThemeDef theme in pack.DungeonThemes)
        {
            IReadOnlyList<TilesetDef> tilesets = DungeonTilesets.TilesetsOf(theme);
            string RoleMaterial(TilesetDef ts, string role) => role switch
            {
                "wall" => ts.SurfaceMaterials?.Wall,
                "floor" => ts.SurfaceMaterials?.Floor,
                "ceiling" => ts.SurfaceMaterials?.Ceiling,
                _ => null,
            } ?? DefaultMaterial(role);
            string SurfacePromptFor(string role, string material) =>
                SurfacePrompt($"A seamless repeating game material texture of {material}, a tileable diffuse albedo. {SurfaceView(role)}");

            for (int i = 0; i < tilesets.Count; i++)
            {
                TilesetDef ts = tilesets[i];
                TilesetTextures textures = DungeonTilesets.TexturesOf(theme, i);

                void AddRole(string role, IReadOnlyList<string> paths)
                {
                    for (int v = 0; v < paths.Count; v++)
                    {
                        string prompt = role == "door"
                            ? SurfacePrompt(
                                $"A single closed heavy fortress door, front orthographic elevation centered in a square frame. Surround material: {RoleMaterial(ts, "wall")}. Dark iron-bound double doors with iron strap hinges, riveted bands, a heavy ring knocker, a recessed carved lintel and plain carved stone surround. The closed door and its plain surround fill the entire square frame edge to edge; flat straight-on elevation view, exact front-on symmetry, crisp silhouette, even mid-tone exposure.")
                            : SurfacePromptFor(role, RoleMaterial(ts, role));
                        list.Add(new("tileset", "theme", paths[v], "png", ImageSize, ImageSize, false,
                            $"{theme.DisplayName} — tileset '{ts.Name}' {role} texture {v + 1}/{paths.Count}: {ts.Description}",
                            prompt,
                            SurfaceRole: role));
                    }
                }

                AddRole("wall", textures.Walls);
                AddRole("floor", textures.Floors);
                AddRole("ceiling", textures.Ceilings);
                AddRole("door", textures.Doors);
            }

            // Theme-level impassable-floor textures: one seamless top-down
            // material per hazard the theme declares, using the same neutral
            // surface style and material language as the tileset surfaces.
            TilesetDef firstTileset = tilesets[0];
            string hazardFloorMaterial = RoleMaterial(firstTileset, "floor");
            foreach ((TileCode hazard, string hazardPath) in DungeonTilesets.HazardTexturesOf(theme))
            {
                string role = TileRules.ImpassableFloorName(hazard)!;
                (string surface, string detail) = hazard switch
                {
                    TileCode.Water => ("water",
                        "dark rippling water with gentle waves, a wet reflective surface and deep teal color"),
                    TileCode.Sewage => ("sewage",
                        "slow murky green-brown sewage with oily swirls, floating scum and a wet sheen"),
                    TileCode.Pit => ("pit",
                        "a bottomless dark rocky chasm material with a jagged dark stone rim and unreadable depth"),
                    TileCode.Lava => ("lava",
                        "molten lava with bright crimson-orange fissures, cooled dark crust plates and ember-orange mineral patches"),
                    TileCode.Mire => ("mire",
                        "thick dark quicksand marsh mire with bog mud, stagnant pools and dark reed fibers"),
                    TileCode.Void => ("void",
                        "an arcane void tear with starless black depths, faint violet rift veins and broken arcane edge fragments"),
                    _ => (role, role),
                };
                string prompt = SurfacePrompt(
                    $"A seamless repeating game material texture of {surface} over {hazardFloorMaterial}, a tileable diffuse albedo. {detail}. {SurfaceView("floor")}");
                list.Add(new("tileset", "theme", hazardPath, "png", ImageSize, ImageSize, false,
                    $"{theme.DisplayName} — {role} impassable floor texture: {theme.Description}",
                    prompt,
                    SurfaceRole: role));
            }

            for (int d = 1; d <= DecorCount; d++)
            {
                list.Add(new("decor", "theme", $"themes/{theme.Id}/decor_{d:00}.png", "png",
                    ImageSize, ImageSize, true,
                    $"{theme.DisplayName} decor prop {d}",
                    Prompt($"{theme.Description} — a single dungeon decoration prop for {theme.DisplayName} (prop {d} of {DecorCount}), single object centered, no background scenery, no frame, no text", transparent: true)));
            }

            // POI markers are rendered as 3D billboards inside the dungeon, so
            // the alpha silhouette is essential: the prompt leads with the
            // isolated-on-transparent anchor (verified qwen-image behaviour;
            // scene words like "crypt" + torchlit base prefix otherwise pull
            // in a full room backdrop).
            string poiPrompt =
                $"Isolated game UI marker icon on a fully transparent background, alpha channel, single floating object centered, no background scenery, no environment, no room, no floor, no pedestal, no walls, no torches, no frame, no text, no watermark. " +
                $"A glowing fantasy RPG point-of-interest marker emblem in the {theme.DisplayName} theme: a luminous diamond-shaped sign with a bright exclamation glyph, ornate metalwork, crisp clearly readable silhouette, clean composition. " +
                $"Art style: {artStyle} {negative} The image has alpha channel and the background is transparent.";
            list.Add(new("poi_marker", "theme", $"themes/{theme.Id}/poi_marker.png", "png",
                ImageSize, ImageSize, true,
                $"{theme.DisplayName} point-of-interest marker",
                $"This is an RGBA image with transparency. {poiPrompt}"));

            list.Add(new("ambience", "theme", $"themes/{theme.Id}/ambience.wav", "wav", 0, 0, false,
                $"{theme.DisplayName} ambience loop", ""));
            list.Add(new("music", "theme", $"themes/{theme.Id}/music.wav", "wav", 0, 0, false,
                $"{theme.DisplayName} music loop", ""));
        }

        // ── Bestiary monsters (unique art keys) ──
        var firstSpeciesByKey = new Dictionary<string, BestiaryEntry>(StringComparer.Ordinal);
        foreach (BestiaryEntry entry in pack.Bestiary)
        {
            firstSpeciesByKey.TryAdd(entry.ArtKey, entry);
        }
        foreach (string artKey in pack.AllMonsterArtKeys)
        {
            firstSpeciesByKey.TryGetValue(artKey, out BestiaryEntry? entry);
            string speciesName = entry?.Name ?? artKey.Replace('_', ' ');
            list.Add(new("monster_art", "monster", $"monsters/{artKey}.png", "png",
                ImageSize, ImageSize, true,
                $"{speciesName} ({pack.Name} monster)",
                Prompt($"a full-body battle sprite of a {speciesName} monster for an RPG encounter, no background scenery, no frame, no text", transparent: true)));
        }

        // ── Bosses ──
        foreach (BossDef boss in pack.Bosses)
        {
            string path = $"bosses/{boss.ArtKey ?? boss.Id}.png";
            string themeName = pack.ThemesById.TryGetValue(boss.ThemeId, out ThemeDef? t) ? t.DisplayName : boss.ThemeId;
            list.Add(new("boss_art", "boss", path, "png", ImageSize, ImageSize, true,
                $"{boss.Name} — {themeName} boss",
                Prompt($"an imposing final boss battle sprite: {boss.Name}, {boss.Description ?? "dread dungeon overlord"}, ruling {themeName}, full-body, dramatic, no background scenery, no frame, no text", transparent: true)));
        }

        // ── NPC portraits (alpha) ──
        foreach (NpcDef npc in pack.Npcs)
        {
            list.Add(new("portrait_npc", "portrait", PortraitCatalog.NpcPortraitKey(npc.Id), "png",
                ImageSize, ImageSize, true,
                $"{npc.Name}, {npc.Role} ({npc.Location})",
                Prompt($"character portrait bust of {npc.Name}, {npc.Role} of {pack.Town.Name} ({npc.Location}). {npc.Persona} Single character centered, no background scenery, no frame, no text", transparent: true)));
        }

        // ── Character portraits (races × base classes, alpha) ──
        foreach (RaceDef race in pack.Races)
        {
            foreach (ClassDef baseClass in pack.Classes.Where(c => c.Tier == "base"))
            {
                string path = $"portraits/characters/{race.Id}_{baseClass.Id}.png";
                list.Add(new("portrait_character", "portrait", path, "png", ImageSize, ImageSize, true,
                    $"{race.Name} {baseClass.Name}",
                    Prompt($"character portrait bust of a {race.Name} {baseClass.Name} — {baseClass.Flavor}. Single character centered, no background scenery, no frame, no text", transparent: true)));
            }
        }

        // ── Castles ──
        foreach (CastleVariant castle in pack.Castles.Where(c => c.HasArt))
        {
            string basePath = $"castles/{castle.Id}";
            list.Add(new("town_backdrop", "castle", $"{basePath}/town_backdrop.png", "png",
                BackdropWidth, BackdropHeight, false,
                $"{castle.DisplayName} backdrop — {castle.Tone}",
                Prompt($"a wide establishing backdrop of {castle.DisplayName} ({castle.Tone}), atmospheric environment art, no characters, no text")));
            list.Add(new("castle_entry", "castle", $"{basePath}/exterior.png", "png",
                BackdropWidth, BackdropHeight, false,
                $"{castle.DisplayName} exterior — {castle.Tone}",
                Prompt($"the exterior view of {castle.DisplayName} ({castle.Tone}), monumental architecture, atmospheric, no text")));
            list.Add(new("castle_entry", "castle", $"{basePath}/interior.png", "png",
                BackdropWidth, BackdropHeight, false,
                $"{castle.DisplayName} interior — {castle.Tone}",
                Prompt($"the grand audience hall interior of {castle.DisplayName} ({castle.Tone}), atmospheric, no text")));
            foreach (string role in PortraitCatalog.OccupantRoles)
            {
                string roleLabel = role == "ruler" ? "Ruler" : role == "warden" ? "Warden" : "Sage";
                list.Add(new("portrait_occupant", "castle", $"{basePath}/occupants/{role}.png", "png",
                    ImageSize, ImageSize, true,
                    $"{castle.DisplayName} {roleLabel}",
                    Prompt($"character portrait bust of the {roleLabel} of {castle.DisplayName} ({castle.Tone}), regal fantasy costume. Single character centered, no background scenery, no frame, no text", transparent: true)));
            }
            list.Add(new("castle_ambient", "castle", $"{basePath}/ambient.wav", "wav", 0, 0, false,
                $"{castle.DisplayName} ambient loop", ""));
            list.Add(new("castle_sigil", "castle", $"{basePath}/sigil.png", "png", ImageSize, ImageSize, false,
                $"{castle.DisplayName} sigil",
                Prompt($"a heraldic sigil emblem for {castle.DisplayName} ({castle.Tone}), centered crest on a dark background, no text")));
        }

        // ── Town ──
        list.Add(new("town_backdrop", "town", "town/town_backdrop.png", "png",
            BackdropWidth, BackdropHeight, false,
            $"{pack.Town.Name} — {pack.Town.Tagline}",
            Prompt($"a wide establishing backdrop of the fantasy town {pack.Town.Name}, {pack.Town.Tagline}, atmospheric environment art, no text")));
        foreach (TownLocationDef location in pack.Town.Locations)
        {
            list.Add(new("town_location", "town", location.Art, "png",
                LocationWidth, LocationHeight, false,
                $"{pack.Town.Name}: {location.Label}",
                Prompt($"a location establishing background for {location.Label} in {pack.Town.Name}. {location.Flavor} Atmospheric environment art, no text")));
        }

        return list;
    }

    /// <summary>
    /// Builds the manifest-covered subset of a pack's assets (the 14-kind
    /// AssetManifest contract: themes/monsters/bosses/portraits/castles/town;
    /// UI entries live outside the manifest).
    /// </summary>
    public static AssetManifest ToManifest(ThemePack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);

        var themes = new List<AssetPack>();
        foreach (ThemeDef theme in pack.DungeonThemes)
        {
            var entries = new List<AssetEntry>();
            foreach (string tsPath in DungeonTilesets.ArtPaths(theme))
            {
                entries.Add(new AssetEntry("tileset", tsPath));
            }
            foreach (string hazardPath in DungeonTilesets.HazardTexturePaths(theme))
            {
                entries.Add(new AssetEntry("tileset", hazardPath));
            }
            for (int d = 1; d <= DecorCount; d++)
            {
                entries.Add(new AssetEntry("decor", $"themes/{theme.Id}/decor_{d:00}.png"));
            }
            entries.Add(new AssetEntry("poi_marker", $"themes/{theme.Id}/poi_marker.png"));
            entries.Add(new AssetEntry("ambience", $"themes/{theme.Id}/ambience.wav"));
            entries.Add(new AssetEntry("music", $"themes/{theme.Id}/music.wav"));
            themes.Add(new AssetPack(theme.Id, entries));
        }

        var monsters = pack.AllMonsterArtKeys
            .Select(k => new AssetEntry("monster_art", $"monsters/{k}.png")).ToList();
        var bosses = pack.Bosses
            .Select(b => new AssetEntry("boss_art", $"bosses/{b.ArtKey ?? b.Id}.png")).ToList();
        var npcPortraits = pack.Npcs
            .Select(n => new AssetEntry("portrait_npc", PortraitCatalog.NpcPortraitKey(n.Id))).ToList();
        var charPortraits = new List<AssetEntry>();
        foreach (RaceDef race in pack.Races)
        {
            foreach (ClassDef baseClass in pack.Classes.Where(c => c.Tier == "base"))
            {
                charPortraits.Add(new AssetEntry("portrait_character",
                    $"portraits/characters/{race.Id}_{baseClass.Id}.png"));
            }
        }

        var castles = new List<AssetPack>();
        foreach (CastleVariant castle in pack.Castles.Where(c => c.HasArt))
        {
            var entries = new List<AssetEntry>
            {
                new("town_backdrop", $"castles/{castle.Id}/town_backdrop.png"),
                new("castle_entry", $"castles/{castle.Id}/exterior.png"),
                new("castle_entry", $"castles/{castle.Id}/interior.png"),
            };
            foreach (string role in PortraitCatalog.OccupantRoles)
            {
                entries.Add(new AssetEntry("portrait_occupant", $"castles/{castle.Id}/occupants/{role}.png"));
            }
            entries.Add(new AssetEntry("castle_ambient", $"castles/{castle.Id}/ambient.wav"));
            entries.Add(new AssetEntry("castle_sigil", $"castles/{castle.Id}/sigil.png"));
            castles.Add(new AssetPack(castle.Id, entries));
        }

        var town = new List<AssetEntry>
        {
            new("town_backdrop", "town/town_backdrop.png"),
        };
        foreach (TownLocationDef loc in pack.Town.Locations)
        {
            town.Add(new AssetEntry("town_location", loc.Art));
        }

        return new AssetManifest(1, themes, monsters, bosses, npcPortraits, charPortraits, castles, town);
    }

    /// <summary>Returns the pack-relative asset paths that are missing on disk under the pack assets root.</summary>
    public static IReadOnlyList<string> MissingOnDisk(ThemePack pack, IReadOnlyList<ThemeAssetSpec>? specs = null)
    {
        ArgumentNullException.ThrowIfNull(pack);
        specs ??= Enumerate(pack);
        var missing = new List<string>();
        string root = pack.AssetsRoot;
        foreach (ThemeAssetSpec spec in specs)
        {
            string full = Path.Combine(root, spec.Path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full))
            {
                missing.Add(spec.Path);
            }
        }
        return missing;
    }
}
