using LlmRpg.Core.Classes;
using LlmRpg.Game.Assets;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Ui;

/// <summary>
/// The loaded hero-card layer art (shared by the town hub + combat):
/// the class-based backdrop images and the styled card-border image. All
/// layers are optional (rule 9): an absent file returns null and the
/// painter falls back to a class-tinted gradient + procedural gothic
/// border.
/// </summary>
internal sealed class HeroCardArtSet
{
    private readonly Dictionary<string, Texture2D?> _backdrops;

    internal HeroCardArtSet(Texture2D? border, CardBorderPieces pieces, Dictionary<string, Texture2D?> backdrops)
    {
        Border = border;
        Pieces = pieces;
        _backdrops = backdrops;
    }

    /// <summary>Legacy full border image (`ui/card_border.png`) — fallback when pieces are absent.</summary>
    internal Texture2D? Border { get; }

    /// <summary>The sliced card-border pieces (4 corners, 4 edges, top flourish).</summary>
    internal CardBorderPieces Pieces { get; }

    internal bool HasBorderArt => Pieces.IsComplete || Border is not null;

    internal static readonly HeroCardArtSet Empty = new(null, CardBorderPieces.Empty, []);

    /// <summary>The base-class backdrop for a class id (branch/elite reuse their base path, like portraits).</summary>
    internal Texture2D? BackdropFor(string? classId)
    {
        string? baseId = HeroCardArt.BaseClassOf(classId);
        return baseId is not null && _backdrops.TryGetValue(baseId, out Texture2D? art) ? art : null;
    }
}

/// <summary>
/// The reusable sliced card-border pieces: four corners + four clean edge
/// tiles + the top-center flourish, cut from <c>ui/card_border.png</c>.
/// Corners stay square; edges stretch/repeat freely.
/// </summary>
internal sealed class CardBorderPieces
{
    internal Texture2D? TopLeft { get; init; }
    internal Texture2D? TopRight { get; init; }
    internal Texture2D? BottomLeft { get; init; }
    internal Texture2D? BottomRight { get; init; }
    internal Texture2D? EdgeTop { get; init; }
    internal Texture2D? EdgeBottom { get; init; }
    internal Texture2D? EdgeLeft { get; init; }
    internal Texture2D? EdgeRight { get; init; }
    internal Texture2D? TopFlourish { get; init; }

    internal bool IsComplete =>
        TopLeft is not null && TopRight is not null && BottomLeft is not null && BottomRight is not null
        && EdgeTop is not null && EdgeBottom is not null && EdgeLeft is not null && EdgeRight is not null
        && TopFlourish is not null;

    internal static readonly CardBorderPieces Empty = new();
}

/// <summary>
/// Loads + caches the hero-card layer textures in LoadContent only
/// (the StatusScene static-cache precedent — no Update/Draw file IO).
/// Asset paths:
///   ui/card_border.png
///   ui/class_backdrops/{fighter|mage|acolyte|rogue}.png
/// </summary>
internal static class HeroCardArt
{
    internal const string BorderPath = "ui/card_border.png";
    internal const string BorderPieceDir = "ui/card_border";

    private static readonly Dictionary<string, Texture2D?> Cache = [];

    internal static HeroCardArtSet Load(AssetLoader assets)
    {
        ArgumentNullException.ThrowIfNull(assets);

        Texture2D? border = LoadCached(assets, BorderPath);
        CardBorderPieces pieces = new()
        {
            TopLeft = LoadCached(assets, $"{BorderPieceDir}/top_left.png"),
            TopRight = LoadCached(assets, $"{BorderPieceDir}/top_right.png"),
            BottomLeft = LoadCached(assets, $"{BorderPieceDir}/bottom_left.png"),
            BottomRight = LoadCached(assets, $"{BorderPieceDir}/bottom_right.png"),
            EdgeTop = LoadCached(assets, $"{BorderPieceDir}/edge_top.png"),
            EdgeBottom = LoadCached(assets, $"{BorderPieceDir}/edge_bottom.png"),
            EdgeLeft = LoadCached(assets, $"{BorderPieceDir}/edge_left.png"),
            EdgeRight = LoadCached(assets, $"{BorderPieceDir}/edge_right.png"),
            TopFlourish = LoadCached(assets, $"{BorderPieceDir}/top_flourish.png"),
        };
        Dictionary<string, Texture2D?> backdrops = [];
        foreach (ClassDef baseClass in ClassTree.All.Where(c => c.Tier == "base"))
        {
            backdrops[baseClass.Id] = LoadCached(assets, $"ui/class_backdrops/{baseClass.Id}.png");
        }

        return new HeroCardArtSet(border, pieces, backdrops);
    }

    /// <summary>The base path id of a class (base → itself; branch → parent base; elite → base).</summary>
    internal static string? BaseClassOf(string? classId)
    {
        if (string.IsNullOrEmpty(classId))
        {
            return null;
        }

        try
        {
            ClassDef def = ClassTree.ById(classId);
            while (def.Tier != "base")
            {
                def = ClassTree.ById(def.ParentId
                    ?? throw new KeyNotFoundException($"Class '{def.Id}' has no parent."));
            }

            return def.Id;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The fallback accent tint for a class when no backdrop image exists.</summary>
    internal static Color FallbackBackdropColor(string? classId) => BaseClassOf(classId) switch
    {
        "fighter" => new Color(92, 48, 42),
        "mage" => new Color(54, 48, 104),
        "acolyte" => new Color(100, 82, 44),
        "rogue" => new Color(40, 78, 58),
        _ => new Color(21, 26, 37),
    };

    private static Texture2D? LoadCached(AssetLoader assets, string path)
    {
        string key = $"{assets.Root}|{path}";
        if (!Cache.TryGetValue(key, out Texture2D? texture))
        {
            texture = assets.LoadTexture(path); // null + Missing record when absent (rule 9)
            Cache[key] = texture;
        }

        return texture;
    }
}
