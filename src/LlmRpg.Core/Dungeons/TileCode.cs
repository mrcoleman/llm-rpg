namespace LlmRpg.Core.Dungeons;

// Tile codes and the char ↔ tile mapping (spec Appendix A.2 / §12.7):
// '#' wall · '.' floor · '+' door · 'D' locked door · 'C' chest · 'U'/'N'
// stairs up/down · 'T' teleport · 'M' monster spawn · 'Q' quest trigger ·
// 'P' point of interest · 'E' entrance · 'X' exit · '*' decor ·
// '~' water · '%' sewage · '^' pit · '=' lava · ':' mire · '_' void (the
// impassable floor hazards). Runtime state (visited / cleared / flag-set) is
// stored alongside the grid, never in the tile code itself. TileRules is the
// semantic layer on top: walls/doors/entrances are wall geometry,
// stairs/floor/hazards are floors, and chests/monsters/POIs are entities on
// a floor cell.

/// <summary>
/// The identity of a dungeon tile (spec Appendix A.2 / §12.7). The enum is
/// the canonical runtime representation; chars exist only at the map-text
/// boundary (see <see cref="TileCodeChars.ToChar(TileCode)"/> and
/// <see cref="TileCodeChars.FromChar(char)"/>).
/// </summary>
public enum TileCode
{
    /// <summary>Solid rock — the only non-walkable tile. Char: <c>#</c>.</summary>
    Wall,

    /// <summary>Open floor. Char: <c>.</c>.</summary>
    Floor,

    /// <summary>An unlocked door. Char: <c>+</c>.</summary>
    Door,

    /// <summary>A locked door (needs a key or lockpick). Char: <c>D</c>.</summary>
    LockedDoor,

    /// <summary>A chest. Char: <c>C</c>.</summary>
    Chest,

    /// <summary>Stairs leading up to the previous level. Char: <c>U</c>.</summary>
    StairsUp,

    /// <summary>Stairs leading down to the next level. Char: <c>N</c>.</summary>
    StairsDown,

    /// <summary>A teleport pad. Char: <c>T</c>.</summary>
    Teleport,

    /// <summary>A monster spawn point. Char: <c>M</c>.</summary>
    MonsterSpawn,

    /// <summary>A quest trigger tile. Char: <c>Q</c>.</summary>
    QuestTrigger,

    /// <summary>A point-of-interest tile — stepping on it shows scripted dialogue. Char: <c>P</c>.</summary>
    PointOfInterest,

    /// <summary>The floor entrance. Char: <c>E</c>.</summary>
    Entrance,

    /// <summary>The floor exit. Char: <c>X</c>.</summary>
    Exit,

    /// <summary>A decorative, non-interactive tile. Char: <c>*</c>.</summary>
    Decor,

    /// <summary>An impassable water surface (a floor tile the player cannot cross). Char: <c>~</c>.</summary>
    Water,

    /// <summary>An impassable sewage channel (a floor tile the player cannot cross). Char: <c>%</c>.</summary>
    Sewage,

    /// <summary>An impassable pit/void (a floor tile the player cannot cross). Char: <c>^</c>.</summary>
    Pit,

    /// <summary>An impassable molten lava surface (a floor tile the player cannot cross). Char: <c>=</c>.</summary>
    Lava,

    /// <summary>An impassable mire/quicksand bog (a floor tile the player cannot cross). Char: <c>:</c>.</summary>
    Mire,

    /// <summary>An impassable arcane void tear (a floor tile the player cannot cross). Char: <c>_</c>.</summary>
    Void,
}

/// <summary>
/// The char ↔ <see cref="TileCode"/> mapping from spec Appendix A.2 / §12.7,
/// with a single table as the source of truth for both directions.
/// </summary>
public static class TileCodeChars
{
    private static readonly (TileCode Code, char Char)[] Table =
    [
        (TileCode.Wall, '#'),
        (TileCode.Floor, '.'),
        (TileCode.Door, '+'),
        (TileCode.LockedDoor, 'D'),
        (TileCode.Chest, 'C'),
        (TileCode.StairsUp, 'U'),
        (TileCode.StairsDown, 'N'),
        (TileCode.Teleport, 'T'),
        (TileCode.MonsterSpawn, 'M'),
        (TileCode.QuestTrigger, 'Q'),
        (TileCode.PointOfInterest, 'P'),
        (TileCode.Entrance, 'E'),
        (TileCode.Exit, 'X'),
        (TileCode.Decor, '*'),
        (TileCode.Water, '~'),
        (TileCode.Sewage, '%'),
        (TileCode.Pit, '^'),
        (TileCode.Lava, '='),
        (TileCode.Mire, ':'),
        (TileCode.Void, '_'),
    ];

    // Field initializers run in declaration order, so both dictionaries are
    // derived from the single Table above.
    private static readonly Dictionary<char, TileCode> CharToCode =
        Table.ToDictionary(entry => entry.Char, entry => entry.Code);

    private static readonly Dictionary<TileCode, char> CodeToChar =
        Table.ToDictionary(entry => entry.Code, entry => entry.Char);

    /// <summary>
    /// Maps a map char to its <see cref="TileCode"/>. The mapping is
    /// case-sensitive ('D' is the locked door; 'd' is not a tile char).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="c"/> is not one of the tile-code chars
    /// (the A.2 glyphs plus the impassable floor hazards ~ % ^ = : _).
    /// NB: <see cref="ArgumentException"/> (not <see cref="KeyNotFoundException"/>)
    /// is the documented failure mode — the input is a lone char, not a
    /// collection key.
    /// </exception>
    public static TileCode FromChar(char c) =>
        CharToCode.TryGetValue(c, out var code) ? code
            : throw new ArgumentException($"'{c}' is not a tile code (spec Appendix A.2).", nameof(c));

    /// <summary>The map char for <paramref name="code"/> (spec Appendix A.2).</summary>
    /// <exception cref="KeyNotFoundException">
    /// Thrown when <paramref name="code"/> is not a defined enum value
    /// (e.g. a cast from an out-of-range integer).
    /// </exception>
    public static char ToChar(this TileCode code) =>
        CodeToChar.TryGetValue(code, out var c) ? c
            : throw new KeyNotFoundException($"{code} has no tile char (spec Appendix A.2).");
}