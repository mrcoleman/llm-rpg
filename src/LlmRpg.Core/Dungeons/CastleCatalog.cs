using LlmRpg.Core.Themes;

namespace LlmRpg.Core.Dungeons;

/// <summary>
/// A castle variant (game spec Appendix A.7, §15.6). <see cref="HasArt"/>
/// marks variants whose art pack ships in the manifest (the manifest's
/// castle pack set); non-art variants take the placeholder path.
/// </summary>
public record CastleVariant(string Id, string DisplayName, string Tone, bool HasArt = true);

/// <summary>The active theme pack's castle variant catalog.</summary>
public static class CastleCatalog
{
    public static IReadOnlyList<CastleVariant> All => ThemePackRegistry.Current.Castles;

    /// <summary>Looks up a variant by id; unknown throws ArgumentException naming it.</summary>
    public static CastleVariant ById(string id) => ThemePackRegistry.Current.CastleById(id);
}
