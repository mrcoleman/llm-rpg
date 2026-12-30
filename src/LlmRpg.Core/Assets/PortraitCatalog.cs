using System.Text.RegularExpressions;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Assets;

// Portrait key catalog over the active theme pack (spec §15.4 + §15.6): the
// pack's races × base classes, roster NPC ids, and castle variants with art
// derive all manifest portrait keys/paths.

public static class PortraitCatalog
{
    private static readonly Regex SnakeStemPattern = new("^[a-z0-9]+(?:_[a-z0-9]+)*$");

    public static IReadOnlyList<string> OccupantRoles { get; } = ["ruler", "warden", "sage"];

    /// <summary>The active pack's race ids × base class ids in declaration order.</summary>
    public static IReadOnlyList<string> CharacterPortraitKeys
    {
        get
        {
            ThemePack pack = ThemePackRegistry.Current;
            var keys = new List<string>();
            foreach (RaceDef race in pack.Races)
            {
                foreach (ClassDef baseClass in pack.Classes.Where(c => c.Tier == "base"))
                {
                    keys.Add($"{race.Id}_{baseClass.Id}");
                }
            }
            return keys;
        }
    }

    /// <summary>The active pack's castle ids that ship art (manifest castle packs).</summary>
    public static IReadOnlyList<string> V1CastleVariants =>
        ThemePackRegistry.Current.CastleArtPacks.Select(c => c.Id).ToArray();

    public static string CharacterPortraitKey(string race, string classId)
    {
        ThemePack pack = ThemePackRegistry.Current;
        if (!pack.RacesById.ContainsKey(race))
        {
            throw new ArgumentException(
                $"Unknown race '{race}' — races must be one of the active theme pack's vocabulary "
                + $"({string.Join(", ", pack.Races.Select(r => r.Id))}).", nameof(race));
        }

        ClassDef def = ClassTree.ById(classId);
        return $"portraits/characters/{race}_{BasePathId(def)}.png";
    }

    /// <summary>
    /// The character's stored portrait path when it is a valid character
    /// portrait reference, else the race × class fallback path. Used by every
    /// scene that renders a party member's portrait.
    /// </summary>
    public static string CharacterPortraitKey(Character character)
    {
        ArgumentNullException.ThrowIfNull(character);

        if (IsSafeCharacterPortraitPath(character.Portrait))
        {
            return character.Portrait!;
        }

        return CharacterPortraitKey(character.Race, character.ClassId);
    }

    /// <summary>
    /// Enumerates the character portraits available in the active theme pack
    /// for a race + gender + class combination. Current packs ship one
    /// race × class portrait per combination; gender-specific files named
    /// <c>{race}_{gender}_{baseClass}.png</c> and numbered variants
    /// (<c>{race}_{baseClass}_01.png</c> etc.) are picked up automatically
    /// when present, with the plain race × class portrait as fallback. The
    /// returned paths are relative to the pack assets root and ordered by
    /// precedence (gender-specific exact → race × class exact → variants).
    /// </summary>
    public static IReadOnlyList<string> CharacterPortraitOptions(string race, string gender, string classId)
    {
        ThemePack pack = ThemePackRegistry.Current;
        if (!pack.RacesById.ContainsKey(race))
        {
            throw new ArgumentException(
                $"Unknown race '{race}' — races must be one of the active theme pack's vocabulary "
                + $"({string.Join(", ", pack.Races.Select(r => r.Id))}).", nameof(race));
        }

        ClassDef def = ClassTree.ById(classId);
        string baseId = BasePathId(def);
        string genderId = (gender ?? string.Empty).Trim().ToLowerInvariant();
        string directory = Path.Combine(pack.AssetsRoot, "portraits", "characters");

        var options = new List<(int Rank, string Path)>();
        if (Directory.Exists(directory))
        {
            string genderStem = genderId.Length > 0 ? $"{race}_{genderId}_{baseId}" : string.Empty;
            string baseStem = $"{race}_{baseId}";

            foreach (string file in Directory.EnumerateFiles(directory, "*.png"))
            {
                string stem = Path.GetFileNameWithoutExtension(file);
                int rank = -1;
                if (genderStem.Length > 0 && string.Equals(stem, genderStem, StringComparison.Ordinal))
                {
                    rank = 0;
                }
                else if (string.Equals(stem, baseStem, StringComparison.Ordinal))
                {
                    rank = 1;
                }
                else if (genderStem.Length > 0 && stem.StartsWith(genderStem + "_", StringComparison.Ordinal))
                {
                    rank = 2;
                }
                else if (stem.StartsWith(baseStem + "_", StringComparison.Ordinal))
                {
                    rank = 3;
                }

                if (rank >= 0)
                {
                    options.Add((rank, $"portraits/characters/{stem}.png"));
                }
            }
        }

        if (options.Count == 0)
        {
            return [$"portraits/characters/{race}_{baseId}.png"];
        }

        return options
            .OrderBy(o => o.Rank)
            .ThenBy(o => o.Path, StringComparer.Ordinal)
            .Select(o => o.Path)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsSafeCharacterPortraitPath(string? portrait)
    {
        if (string.IsNullOrWhiteSpace(portrait))
        {
            return false;
        }

        string path = portrait.Trim();
        return path.StartsWith("portraits/characters/", StringComparison.Ordinal)
            && path.EndsWith(".png", StringComparison.Ordinal)
            && !path.Contains("..", StringComparison.Ordinal)
            && !path.Contains('\\', StringComparison.Ordinal);
    }

    public static string NpcPortraitKey(string npcId)
    {
        if (npcId.Length == 0 || !SnakeStemPattern.IsMatch(npcId))
        {
            throw new ArgumentException(
                $"Invalid NPC portrait id '{npcId}' — ids must be non-empty snake_case segments "
                + "(^[a-z0-9]+(?:_[a-z0-9]+)*$, the AssetManifest path-segment rule).", nameof(npcId));
        }

        return $"portraits/npc/{npcId}.png";
    }

    public static string? CastleOccupantKey(string variantId, string role)
    {
        CastleVariant variant = CastleCatalog.ById(variantId);
        if (!OccupantRoles.Contains(role, StringComparer.Ordinal))
        {
            throw new ArgumentException(
                $"Unknown occupant role '{role}' — roles must be one of "
                + $"({string.Join(", ", OccupantRoles)}).", nameof(role));
        }

        return variant.HasArt ? $"castles/{variant.Id}/occupants/{role}.png" : null;
    }

    private static string BasePathId(ClassDef def)
    {
        ClassDef current = def;
        while (current.Tier != "base")
        {
            current = ClassTree.ById(current.ParentId
                ?? throw new InvalidOperationException(
                    $"Class '{current.Id}' (tier '{current.Tier}') declares no parent — ClassTree drift."));
        }

        return current.Id;
    }
}
