using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace LlmRpg.Game.Scenes;

// M13 T13.1 — the smooth first-person raycast renderer for DiveScene
// (replacing the M5/T4.2 three-quad first-person view). Owner feedback
// (post-M14): BattleScene borrows the DiveScene instance as its full-bleed
// combat backdrop — combat happens INSIDE the dungeon, so the fight stands
// in the corridor the encounter triggered in. Prototype reference:
// `renderFrame` in docs/reference/crypts-of-valoria-prototype.html — a DDA
// wall raycast with distance fog + side shading, textured floor/ceiling,
// z-buffered billboard sprites, floating dust motes, and a smoothly
// interpolated camera with a step head-bob.
//
// MONOGAME DESIGN (R13.1):
//  * Walls: one DDA ray per 2-px screen column; the wall layer is
//    TileRules.IsWallLayer (walls, doors, locked doors and entrances). Each hit
//    draws one textured column quad from the theme tileset's individual
//    wall/door textures. Multiple variants per surface role are picked
//    deterministically per world cell. Locked doors use the door texture with
//    the palette's goldenrod tint; side walls are shaded (0.78×) and every
//    column is fogged toward the prototype's dark teal (12,22,26).
//  * Floor/ceiling: exact per-pixel floor-casting is CPU-rendered into a
//    reusable 384×240 texture (one SetData per frame in PrepareFrame, BEFORE
//    the scene's single SpriteBatch.Begin) and stretched over the viewport.
//    The individual floor/ceiling textures tile in true world space,
//    including during smooth rotation, and blend toward the fog colour.
//    Floor-layer tiles get their own floor-cast look: stairs are step-pattern
//    floors (never billboards), and impassable floors — water (~), sewage (%),
//    pits (^), lava (=), mire (:) and void (_) — use the theme's generated
//    hazard floor textures when present, with animated procedural fallbacks
//    otherwise (never walls).
//  * Entities/billboards: room entities only — chests, monsters/bosses,
//    quest triggers, POIs, teleports, exits and decor — using theme monster
//    art, decor sprites and generated pixel-art fallbacks. Doors/entrances are
//    wall geometry, stairs are floor tiles and hazards are floor surfaces, so
//    none of them become billboards. Sprites are sorted far→near and split
//    into screen runs that pass the per-column z-buffer, so walls occlude
//    them correctly.
//  * Camera: logical `DungeonRunner` position/facing stay the ONLY source of
//    truth; the renderer eases camera x/y/angle toward them (0.20/frame,
//    prototype 0.18) with a decaying step head-bob and blocked-move shake.
//    Floor/teleport jumps snap (floor change or >2.5-tile jump).
//  * Placeholder tier (rule 9): no tileset → flat-colour wall columns +
//    flat-colour floor/ceiling (still raycast, fogged and smooth); generated
//    billboards still draw. No file IO in Update/Draw; no per-frame texture
//    creation; all textures load once in LoadContent.

/// <summary>
/// One tileset's loaded individual surface textures (each list may hold
/// multiple variants). Missing files are null entries and degrade to the
/// renderer's placeholder tier.
/// </summary>
public sealed record TilesetTextureSet(
    IReadOnlyList<Texture2D?> Walls,
    IReadOnlyList<Texture2D?> Floors,
    IReadOnlyList<Texture2D?> Ceilings,
    IReadOnlyList<Texture2D?> Doors,
    IReadOnlyDictionary<TileCode, Texture2D?>? HazardFloors = null);

/// <summary>
/// M13 T13.1 — the smooth raycast 3D dungeon view (walls, floor/ceiling,
/// billboards, motes, camera interpolation + step bob). A shared scene
/// component: DiveScene owns the instance (the navigation view); BattleScene
/// borrows the same instance as its full-bleed combat backdrop (owner
/// feedback — combat happens INSIDE the dungeon, so the fight stands in the
/// corridor the encounter triggered in; the paused DiveScene underneath the
/// stack top never touches the view while the battle owns the frame).
/// </summary>
public sealed class RaycastView
{
    // ═══ Tunable constants (ONE block) ═════════════════════════════════

    // Camera / projection (prototype fov = π / 2.6).
    private static readonly float TanHalfFov = MathF.Tan(MathF.PI / 2.6f / 2f);
    private const float CameraLerp = 0.20f;
    private const float CameraSnapDistance = 2.5f;

    // Wall raycaster: 2-px columns (prototype `step = 2`).
    private const int WallColumnStep = 2;
    private const int MaxRayStepsBase = 8;

    // CPU floor/ceiling texture resolution (stretched over the view).
    private const int FloorTexWidth = 384;
    private const int FloorTexHeight = 240;

    // Pointer-sized buffer guard — 1024-px window viewport is the ceiling.
    private const int MaxZBufferWidth = 1024;

    // Atmosphere.
    private const float MaxFog = 0.84f;
    private const float FogPerTile = 0.12f;
    private const float SideShade = 0.78f;
    private const float BobPixels = 8f;
    private const float BobDecay = 0.82f;
    private const float BumpPixels = 5f;
    private const float BumpDecay = 0.82f;

    private const int MoteCount = 28;

    private static readonly Color FogColor = new(12, 22, 26);
    private static readonly Color CeilingBandColor = new(36, 30, 26);
    private static readonly Color FloorBandColor = new(52, 42, 36);
    private static readonly Color WallFallbackColor = new(51, 51, 51);
    private static readonly Color DoorFallbackColor = new(197, 155, 79);
    private static readonly Color LockedFallbackColor = new(184, 134, 11);

    // Floor-layer hazard and stair palette (procedural floor-cast detail —
    // works with or without theme floor textures).
    private static readonly Color WaterDeepColor = new(14, 55, 86);
    private static readonly Color WaterShallowColor = new(47, 122, 158);
    private static readonly Color SewageDeepColor = new(38, 46, 22);
    private static readonly Color SewageShallowColor = new(96, 102, 42);
    private static readonly Color PitDeepColor = new(5, 7, 10);
    private static readonly Color PitRimColor = new(34, 28, 38);
    private static readonly Color LavaDeepColor = new(88, 18, 8);
    private static readonly Color LavaGlowColor = new(255, 142, 36);
    private static readonly Color MireDeepColor = new(42, 35, 22);
    private static readonly Color MireShallowColor = new(96, 84, 44);
    private static readonly Color VoidDeepColor = new(9, 4, 24);
    private static readonly Color VoidRiftColor = new(108, 52, 176);
    private static readonly Color StairsDarkColor = new(24, 56, 68);
    private static readonly Color StairsLightColor = new(58, 112, 130);
    private static readonly Color StairsAccentColor = new(125, 211, 252);

    private readonly Color[] _floorPixels = new Color[FloorTexWidth * FloorTexHeight];
    private readonly float[] _zBuffer = new float[MaxZBufferWidth];
    private readonly List<Billboard> _billboards = [];

    private Texture2D _white = null!;
    private Texture2D _floorTexture = null!;

    private sealed record SurfaceArt(
        Texture2D? Texture,
        Color[]? Pixels,
        int Width,
        int Height);

    private sealed record TilesetArt(
        SurfaceArt[] Walls,
        SurfaceArt[] Doors,
        SurfaceArt[] Floors,
        SurfaceArt[] Ceilings,
        IReadOnlyDictionary<TileCode, SurfaceArt> HazardFloors);

    private static readonly TilesetArt EmptyTileset =
        new([], [], [], [], new Dictionary<TileCode, SurfaceArt>());
    private TilesetArt[] _tilesets = [EmptyTileset];

    private Texture2D[] _decor = [];
    private readonly Dictionary<string, Texture2D> _monsterArt = new(StringComparer.Ordinal);
    private Texture2D? _fallbackMonsterArt;
    private string _themeId = "";

    // Generated pixel-art fallback entity billboards (no file IO).
    private Texture2D _chestTexture = null!;
    private Texture2D _openedChestTexture = null!;
    private Texture2D _teleportTexture = null!;
    private Texture2D _exitTexture = null!;
    private Texture2D _monsterTexture = null!;
    private Texture2D _questTexture = null!;
    private Texture2D _poiFallbackTexture = null!;
    private Texture2D? _poiMarkerTexture;
    private Texture2D _decorFallbackTexture = null!;

    // Camera pose (tile coordinates with the y axis growing south, angle in
    // radians: North = −π/2, East = 0, South = π/2, West = π).
    private float _camX;
    private float _camY;
    private float _camAngle;
    private int _lastFloor = -1;
    private float _stepBob;
    private float _bump;
    private float _animPhase;

    private struct Mote
    {
        public float X;
        public float Y;
        public float Vx;
        public float Vy;
        public float Radius;
        public float Alpha;
        public float Phase;
    }

    private Mote[] _motes = [];

    private struct Billboard
    {
        public int CellX;
        public int CellY;
        public Texture2D Texture;
        public float Scale;
        public Color Tint;
        public bool Breathing;
        public float Seed;
        public float Distance;
    }

    /// <summary>The current interpolated camera angle (used by the chart arrow + compass).</summary>
    public float CameraAngle => _camAngle;

    // ---- Load / camera lifecycle ----

    /// <summary>
    /// Loads the renderer's assets once, in the scene's LoadContent: each
    /// tileset's individual wall/floor/ceiling/door textures (empty/null for
    /// the flat-colour placeholder tier), decor sprites, monster art
    /// dictionary, plus the dynamic floor/ceiling texture, generated entity
    /// billboard fallbacks and deterministic mote field. No file IO happens here
    /// directly (the scene's AssetLoader already did the reads) and nothing is
    /// allocated per frame.
    /// </summary>
    public void LoadContent(
        GraphicsDevice graphicsDevice,
        Texture2D white,
        IReadOnlyList<TilesetTextureSet> tilesets,
        Texture2D[] decor,
        IReadOnlyDictionary<string, Texture2D> monsterArt,
        string themeId,
        Texture2D? poiMarker = null)
    {
        _white = white;
        _themeId = themeId;
        _poiMarkerTexture = poiMarker;
        _decor = decor;
        _monsterArt.Clear();
        foreach ((string key, Texture2D texture) in monsterArt)
        {
            _monsterArt[key] = texture;
        }

        _fallbackMonsterArt = null;
        try
        {
            foreach (string key in MonsterArtMap.ArtKeysForTheme(themeId))
            {
                if (_monsterArt.TryGetValue(key, out Texture2D? texture))
                {
                    _fallbackMonsterArt = texture;
                    break;
                }
            }
        }
        catch (Exception)
        {
            // Unknown theme ids degrade to the generated monster fallback.
        }

        _floorTexture = new Texture2D(graphicsDevice, FloorTexWidth, FloorTexHeight);
        _tilesets = BuildTilesetArts(tilesets);

        CreateBillboardFallbacks(graphicsDevice);
        InitMotes();
    }

    /// <summary>Snaps the smooth camera exactly onto the runner's logical pose (entry/floor change/teleport).</summary>
    public void SnapCamera(DungeonRunner runner)
    {
        _camX = runner.Position.X + 0.5f;
        _camY = runner.Position.Y + 0.5f;
        _camAngle = AngleFor(runner.Facing);
        _lastFloor = runner.FloorIndex;
    }

    /// <summary>A successful step started — kick the head-bob (decays in UpdateCamera).</summary>
    public void OnStep() => _stepBob = 1f;

    /// <summary>A blocked step bumped the wall — kick the brief shake.</summary>
    public void OnBlocked() => _bump = 1f;

    /// <summary>
    /// One frame of camera smoothing (called every Update, independent of
    /// input): ease x/y/angle toward the runner's logical pose, snap on a
    /// floor change or a jump larger than <see cref="CameraSnapDistance"/>
    /// (stairs/teleport), decay the step bob + bump, advance the mote field
    /// and breathing phase. Deterministic per call sequence — no wall clock.
    /// </summary>
    public void UpdateCamera(DungeonRunner runner)
    {
        _stepBob *= BobDecay;
        _bump *= BumpDecay;
        _animPhase += 0.045f;

        for (int i = 0; i < _motes.Length; i++)
        {
            ref Mote m = ref _motes[i];
            m.X += m.Vx;
            m.Y += m.Vy;
            if (m.Y < -0.02f)
            {
                m.Y = 1.02f;
            }
            else if (m.Y > 1.02f)
            {
                m.Y = -0.02f;
            }

            if (m.X < -0.02f)
            {
                m.X = 1.02f;
            }
            else if (m.X > 1.02f)
            {
                m.X = -0.02f;
            }
        }

        float targetX = runner.Position.X + 0.5f;
        float targetY = runner.Position.Y + 0.5f;
        float targetAngle = AngleFor(runner.Facing);
        int floor = runner.FloorIndex;

        float dx = targetX - _camX;
        float dy = targetY - _camY;
        if (floor != _lastFloor || dx * dx + dy * dy > CameraSnapDistance * CameraSnapDistance)
        {
            _camX = targetX;
            _camY = targetY;
            _camAngle = targetAngle;
            _lastFloor = floor;
            return;
        }

        _camX += dx * CameraLerp;
        _camY += dy * CameraLerp;
        float delta = targetAngle - _camAngle;
        while (delta > MathF.PI)
        {
            delta -= MathF.PI * 2f;
        }

        while (delta < -MathF.PI)
        {
            delta += MathF.PI * 2f;
        }

        _camAngle += delta * CameraLerp;
    }

    /// <summary>
    /// Pre-batch per-frame preparation: renders the textured floor/ceiling
    /// (or flat-colour placeholder gradient with fog) into the reusable
    /// dynamic texture. MUST be called before the scene's single
    /// <c>SpriteBatch.Begin</c>. No allocations, no file IO.
    /// </summary>
    public void PrepareFrame(DungeonRunner runner, Rectangle view)
    {
        if (view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        float verticalOffset = CurrentVerticalOffset();
        float verticalNorm = verticalOffset / view.Height;

        float dirX = MathF.Cos(_camAngle);
        float dirY = MathF.Sin(_camAngle);
        float planeX = -dirY * TanHalfFov;
        float planeY = dirX * TanHalfFov;

        float fogR = FogColor.R;
        float fogG = FogColor.G;
        float fogB = FogColor.B;

        FloorFile currentFloor = runner.CurrentFloor;
        Grid currentGrid = runner.CurrentGrid;

        for (int py = 0; py < FloorTexHeight; py++)
        {
            float vy = (py + 0.5f) / FloorTexHeight - 0.5f - verticalNorm;
            bool ceiling = vy < 0f;
            float absVy = MathF.Abs(vy);
            if (absVy < 0.0005f)
            {
                absVy = 0.0005f;
            }

            float dist = 0.5f / absVy;
            float fog = MathF.Min(MaxFog, dist * FogPerTile);
            float invFog = 1f - fog;

            float baseX = _camX + dirX * dist;
            float baseY = _camY + dirY * dist;
            float cx0 = (1f / FloorTexWidth) - 1f;
            float stepX = planeX * dist * (2f / FloorTexWidth);
            float stepY = planeY * dist * (2f / FloorTexWidth);
            float wx = baseX + planeX * dist * cx0;
            float wy = baseY + planeY * dist * cx0;

            float shade = ceiling ? 0.88f : 1f;
            int rowStart = py * FloorTexWidth;

            for (int px = 0; px < FloorTexWidth; px++, wx += stepX, wy += stepY)
            {
                Color baseColor;
                int cellX = (int)MathF.Floor(wx);
                int cellY = (int)MathF.Floor(wy);
                float localX = wx - cellX;
                float localY = wy - cellY;
                TilesetArt art = TilesetAt(DungeonTilesets.IndexAt(currentFloor, cellX, cellY));

                TileCode tile = TileCode.Wall;
                bool hasTile = !ceiling && currentGrid.InBounds(cellX, cellY);
                if (hasTile)
                {
                    tile = currentGrid.Get(cellX, cellY);
                }

                // Theme-generated hazard floor textures take precedence for
                // impassable floors; when absent, the procedural palette
                // below keeps the placeholder tier readable.
                SurfaceArt? hazardSurface = null;
                if (hasTile && TileRules.IsImpassableFloor(tile))
                {
                    art.HazardFloors.TryGetValue(tile, out hazardSurface);
                }

                SurfaceArt? surface = hazardSurface
                    ?? PickSurface(ceiling ? art.Ceilings : art.Floors, cellX, cellY);
                bool textured = surface is { Pixels: { } pixels, Width: > 0, Height: > 0 };
                if (textured)
                {
                    int tx = (int)(localX * surface!.Width);
                    int ty = (int)(localY * surface.Height);
                    if (tx < 0) tx = 0; else if (tx >= surface.Width) tx = surface.Width - 1;
                    if (ty < 0) ty = 0; else if (ty >= surface.Height) ty = surface.Height - 1;
                    baseColor = surface.Pixels![ty * surface.Width + tx];
                }
                else
                {
                    baseColor = ceiling ? CeilingBandColor : FloorBandColor;
                }

                // Floor-layer semantics: stairs and untemplated impassable
                // floor hazards are drawn in the floor-cast (not as wall
                // columns or billboards). Entities sit on the plain floor
                // substrate; textured hazards use their theme floor texture.
                if (hasTile && tile is (TileCode.StairsUp or TileCode.StairsDown))
                {
                    baseColor = FloorFeatureColor(tile, baseColor, localX, localY, wx, wy, _animPhase);
                }
                else if (hasTile && TileRules.IsImpassableFloor(tile) && hazardSurface is null)
                {
                    baseColor = FloorFeatureColor(tile, baseColor, localX, localY, wx, wy, _animPhase);
                }

                float r = baseColor.R * shade;
                float g = baseColor.G * shade;
                float b = baseColor.B * shade;
                byte rr = (byte)Math.Clamp(r * invFog + fogR * fog, 0f, 255f);
                byte gg = (byte)Math.Clamp(g * invFog + fogG * fog, 0f, 255f);
                byte bb = (byte)Math.Clamp(b * invFog + fogB * fog, 0f, 255f);
                _floorPixels[rowStart + px] = new Color(rr, gg, bb);
            }
        }

        _floorTexture.SetData(_floorPixels);
    }

    /// <summary>
    /// Procedural floor-cast appearance for floor-layer features: impassable
    /// floors (water, sewage, pits, lava, mire, void — used when the theme's
    /// hazard floor texture is absent) plus up/down stairs. Blends with the
    /// theme's floor texture when present so both the textured tier and the
    /// flat-colour placeholder tier stay readable.
    /// </summary>
    private static Color FloorFeatureColor(
        TileCode tile, Color baseFloor, float localX, float localY, float wx, float wy, float phase)
    {
        switch (tile)
        {
            case TileCode.Water:
            {
                float wave = 0.5f + 0.5f * MathF.Sin(wx * 2.1f + wy * 1.4f + phase * 2.2f);
                float ripple = 0.5f + 0.5f * MathF.Sin(wx * 4.3f - wy * 3.1f - phase * 1.4f);
                Color water = BlendColor(WaterDeepColor, WaterShallowColor, wave * 0.7f + ripple * 0.3f);
                return BlendColor(baseFloor, water, 0.82f);
            }
            case TileCode.Sewage:
            {
                float swirl = 0.5f + 0.5f * MathF.Sin(wx * 2.7f - wy * 1.9f + phase * 1.5f);
                float clump = 0.5f + 0.5f * MathF.Sin(wx * 5.1f + wy * 4.7f + phase * 0.8f);
                Color muck = BlendColor(SewageDeepColor, SewageShallowColor, swirl * 0.65f + clump * 0.35f);
                return BlendColor(baseFloor, muck, 0.86f);
            }
            case TileCode.Pit:
            {
                // Near-black void with a slightly lighter rocky rim at the
                // cell edges so pits read as holes in the floor.
                float edge = MathF.Min(MathF.Min(localX, 1f - localX), MathF.Min(localY, 1f - localY));
                float rim = Math.Clamp(1f - edge * 5f, 0f, 1f);
                Color pit = BlendColor(PitDeepColor, PitRimColor, rim * 0.7f);
                return BlendColor(baseFloor, pit, 0.94f);
            }
            case TileCode.Lava:
            {
                float vein = 0.5f + 0.5f * MathF.Sin(wx * 3.2f + wy * 2.6f + phase * 1.9f);
                float crust = 0.5f + 0.5f * MathF.Sin(wx * 7.1f - wy * 5.3f - phase * 0.7f);
                Color lava = BlendColor(LavaDeepColor, LavaGlowColor, vein * 0.7f + crust * 0.3f);
                return BlendColor(baseFloor, lava, 0.92f);
            }
            case TileCode.Mire:
            {
                float bog = 0.5f + 0.5f * MathF.Sin(wx * 1.9f - wy * 2.2f + phase * 1.1f);
                float gloop = 0.5f + 0.5f * MathF.Sin(wx * 4.7f + wy * 3.9f + phase * 0.6f);
                Color mire = BlendColor(MireDeepColor, MireShallowColor, bog * 0.6f + gloop * 0.4f);
                return BlendColor(baseFloor, mire, 0.88f);
            }
            case TileCode.Void:
            {
                float rift = 0.5f + 0.5f * MathF.Sin(wx * 2.4f + wy * 1.7f - phase * 2.0f);
                float spark = 0.5f + 0.5f * MathF.Sin(wx * 9.0f + wy * 7.0f + phase * 1.3f);
                Color voidColor = BlendColor(VoidDeepColor, VoidRiftColor, rift * 0.45f + spark * 0.18f);
                return BlendColor(baseFloor, voidColor, 0.95f);
            }
            case TileCode.StairsUp:
            case TileCode.StairsDown:
            {
                // Stairs are floor tiles: horizontal step bands + a centre
                // guide strip, slightly brighter for up and cooler for down.
                float band = 0.5f + 0.5f * MathF.Cos(localY * MathF.PI * 6f);
                Color stairBase = BlendColor(StairsDarkColor, StairsLightColor, band * 0.75f);
                if (tile == TileCode.StairsDown)
                {
                    stairBase = new Color((byte)(stairBase.R * 0.78f), (byte)(stairBase.G * 0.82f), (byte)(stairBase.B * 0.9f));
                }
                float center = MathF.Abs(localX - 0.5f);
                if (center < 0.07f)
                {
                    stairBase = BlendColor(stairBase, StairsAccentColor, 0.75f);
                }
                return BlendColor(baseFloor, stairBase, 0.78f);
            }
            default:
                return baseFloor;
        }
    }

    private static Color BlendColor(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return new Color(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t),
            (byte)(a.A + (b.A - a.A) * t));
    }

    private static TilesetArt[] BuildTilesetArts(IReadOnlyList<TilesetTextureSet> textures)
    {
        if (textures.Count == 0)
        {
            return [EmptyTileset];
        }

        var arts = new TilesetArt[textures.Count];
        for (int i = 0; i < textures.Count; i++)
        {
            TilesetTextureSet set = textures[i];
            arts[i] = new TilesetArt(
                BuildSurfaces(set.Walls, needsPixels: false),
                BuildSurfaces(set.Doors, needsPixels: false),
                BuildSurfaces(set.Floors, needsPixels: true),
                BuildSurfaces(set.Ceilings, needsPixels: true),
                BuildHazardFloors(set.HazardFloors));
        }
        return arts;
    }

    private static IReadOnlyDictionary<TileCode, SurfaceArt> BuildHazardFloors(
        IReadOnlyDictionary<TileCode, Texture2D?>? textures)
    {
        var result = new Dictionary<TileCode, SurfaceArt>();
        if (textures is null)
        {
            return result;
        }
        foreach ((TileCode tile, Texture2D? texture) in textures)
        {
            if (texture is null || texture.Width <= 0 || texture.Height <= 0)
            {
                continue;
            }
            var pixels = new Color[texture.Width * texture.Height];
            texture.GetData(pixels);
            result[tile] = new SurfaceArt(texture, pixels, texture.Width, texture.Height);
        }
        return result;
    }

    private static SurfaceArt[] BuildSurfaces(IReadOnlyList<Texture2D?> textures, bool needsPixels)
    {
        var result = new List<SurfaceArt>(textures.Count);
        foreach (Texture2D? texture in textures)
        {
            if (texture is null || texture.Width <= 0 || texture.Height <= 0)
            {
                continue;
            }
            Color[]? pixels = null;
            if (needsPixels)
            {
                pixels = new Color[texture.Width * texture.Height];
                texture.GetData(pixels);
            }
            result.Add(new SurfaceArt(texture, pixels, texture.Width, texture.Height));
        }
        return result.ToArray();
    }

    /// <summary>
    /// Deterministic variant choice for a world cell: the same cell always
    /// picks the same texture within a surface role, while neighbouring cells
    /// mix all available variants.
    /// </summary>
    private static SurfaceArt? PickSurface(SurfaceArt[] surfaces, int cellX, int cellY)
    {
        if (surfaces.Length == 0)
        {
            return null;
        }
        if (surfaces.Length == 1)
        {
            return surfaces[0];
        }
        uint hash = unchecked((uint)(cellX * 73856093) ^ (uint)(cellY * 19349663));
        return surfaces[hash % (uint)surfaces.Length];
    }

    private TilesetArt TilesetAt(int index) =>
        _tilesets.Length == 0 ? EmptyTileset : _tilesets[Math.Clamp(index, 0, _tilesets.Length - 1)];

    // ---- 3D view rendering ----

    /// <summary>
    /// Draws the full 3D view inside <paramref name="view"/> using the
    /// scene's already-Begun SpriteBatch: floor/ceiling texture, raycast
    /// wall columns, z-buffered billboards, dust motes and a soft vignette.
    /// </summary>
    public void DrawView(SpriteBatch batch, DungeonRunner runner, Rectangle view)
    {
        if (view.Width <= 0 || view.Height <= 0)
        {
            return;
        }

        int zbufWidth = Math.Min(view.Width, MaxZBufferWidth);

        // 1 — floor + ceiling (the dynamic texture already covers both).
        batch.Draw(_floorTexture, view, Color.White);

        float dirX = MathF.Cos(_camAngle);
        float dirY = MathF.Sin(_camAngle);
        float planeX = -dirY * TanHalfFov;
        float planeY = dirX * TanHalfFov;

        // 2 — raycast wall columns.
        DrawWalls(batch, runner, view, zbufWidth, dirX, dirY, planeX, planeY);

        // 3 — billboards (far → near, clipped by walls + the z-buffer).
        DrawBillboards(batch, runner, view, zbufWidth, dirX, dirY, planeX, planeY);

        // 4 — floating dust motes + subtle vignette.
        DrawMotes(batch, view);
        DrawVignette(batch, view);
    }

    private void DrawWalls(
        SpriteBatch batch,
        DungeonRunner runner,
        Rectangle view,
        int zbufWidth,
        float dirX,
        float dirY,
        float planeX,
        float planeY)
    {
        Grid grid = runner.CurrentGrid;
        DungeonState state = runner.State;
        int floor = runner.FloorIndex;
        int width = view.Width;
        int height = view.Height;
        float halfHeight = height * 0.5f;
        float verticalOffset = CurrentVerticalOffset();

        int startX = (int)MathF.Floor(_camX);
        int startY = (int)MathF.Floor(_camY);
        int maxSteps = (grid.Width + grid.Height) * 2 + MaxRayStepsBase;

        for (int x = 0; x < width; x += WallColumnStep)
        {
            int colWidth = Math.Min(WallColumnStep, width - x);
            float cx = 2f * (x + colWidth * 0.5f) / width - 1f;
            float rdx = dirX + planeX * cx;
            float rdy = dirY + planeY * cx;

            int mapX = startX;
            int mapY = startY;
            float deltaDistX = rdx == 0f ? 1e30f : MathF.Abs(1f / rdx);
            float deltaDistY = rdy == 0f ? 1e30f : MathF.Abs(1f / rdy);
            int stepX = rdx < 0f ? -1 : 1;
            int stepY = rdy < 0f ? -1 : 1;
            float sideDistX = rdx < 0f
                ? (_camX - mapX) * deltaDistX
                : (mapX + 1f - _camX) * deltaDistX;
            float sideDistY = rdy < 0f
                ? (_camY - mapY) * deltaDistY
                : (mapY + 1f - _camY) * deltaDistY;

            bool hit = false;
            int side = 0;
            TileCode tile = TileCode.Wall;
            string hitKey = string.Empty;

            for (int i = 0; i < maxSteps; i++)
            {
                if (sideDistX < sideDistY)
                {
                    sideDistX += deltaDistX;
                    mapX += stepX;
                    side = 0;
                }
                else
                {
                    sideDistY += deltaDistY;
                    mapY += stepY;
                    side = 1;
                }

                if (!grid.InBounds(mapX, mapY))
                {
                    hit = true;
                    tile = TileCode.Wall;
                    hitKey = string.Empty;
                    break;
                }

                tile = grid.Get(mapX, mapY);
                hitKey = DungeonCells.CellKey(floor, mapX, mapY);
                if (TileRules.IsWallLayer(tile))
                {
                    hit = true;
                    break;
                }
            }

            float dist = side == 0 ? sideDistX - deltaDistX : sideDistY - deltaDistY;
            if (!hit || dist < 0.05f)
            {
                dist = 0.05f;
            }

            for (int k = 0; k < colWidth && x + k < zbufWidth; k++)
            {
                _zBuffer[x + k] = dist;
            }

            float lineHeight = height / dist;
            float rawTop = view.Y + halfHeight - lineHeight * 0.5f + verticalOffset;
            float rawBottom = rawTop + lineHeight;
            int destTop = (int)MathF.Floor(MathF.Max(rawTop, view.Top));
            int destBottom = (int)MathF.Ceiling(MathF.Min(rawBottom, view.Bottom));
            if (destBottom <= destTop)
            {
                continue;
            }

            bool isDoor = tile is TileCode.Door or TileCode.LockedDoor or TileCode.Entrance;
            bool locked = tile == TileCode.LockedDoor && !state.UnlockedDoors.Contains(hitKey);
            int destX = view.X + x;
            int destWidth = colWidth;
            TilesetArt wallArt = TilesetAt(DungeonTilesets.IndexAt(runner.CurrentFloor, mapX, mapY));
            SurfaceArt? wallSurface = PickSurface(isDoor ? wallArt.Doors : wallArt.Walls, mapX, mapY);

            if (wallSurface?.Texture is not null)
            {
                float wallX = side == 0
                    ? _camY + dist * rdy
                    : _camX + dist * rdx;
                wallX -= MathF.Floor(wallX);
                int texX = (int)(wallX * wallSurface.Width);
                if ((side == 0 && rdx > 0f) || (side == 1 && rdy < 0f))
                {
                    texX = wallSurface.Width - 1 - texX;
                }

                texX = Math.Clamp(texX, 0, wallSurface.Width - 1);

                float topFrac = (destTop - rawTop) / lineHeight;
                float bottomFrac = (destBottom - rawTop) / lineHeight;
                int srcY = (int)MathF.Floor(Math.Clamp(topFrac, 0f, 1f) * wallSurface.Height);
                int srcBottom = (int)MathF.Ceiling(Math.Clamp(bottomFrac, 0f, 1f) * wallSurface.Height);
                if (srcY >= wallSurface.Height)
                {
                    continue;
                }

                int srcH = Math.Max(1, Math.Min(srcBottom, wallSurface.Height) - srcY);
                Color tint = WallTint(locked, side, dist);
                batch.Draw(
                    wallSurface.Texture,
                    new Rectangle(destX, destTop, destWidth, destBottom - destTop),
                    new Rectangle(texX, srcY, 1, srcH),
                    tint);
            }
            else
            {
                Color baseColor = isDoor
                    ? (locked ? LockedFallbackColor : DoorFallbackColor)
                    : WallFallbackColor;
                Color shaded = ApplyFog(baseColor, side == 1 ? SideShade : 1f, dist);
                batch.Draw(
                    _white,
                    new Rectangle(destX, destTop, destWidth, destBottom - destTop),
                    shaded);
            }
        }
    }

    private void DrawBillboards(
        SpriteBatch batch,
        DungeonRunner runner,
        Rectangle view,
        int zbufWidth,
        float dirX,
        float dirY,
        float planeX,
        float planeY)
    {
        Grid grid = runner.CurrentGrid;
        DungeonState state = runner.State;
        int floor = runner.FloorIndex;
        _billboards.Clear();

        for (int y = 0; y < grid.Height; y++)
        {
            for (int x = 0; x < grid.Width; x++)
            {
                TileCode raw = grid.Get(x, y);
                if (TileRules.IsWallLayer(raw))
                {
                    continue; // walls, doors and entrances are wall geometry
                }

                string key = DungeonCells.CellKey(floor, x, y);
                TileCode tile = RenderedTile(raw, key, state);
                Texture2D? texture = null;
                float scale = 0.72f;
                Color tint = Color.White;
                bool breathing = false;

                // Only room entities become billboards here. Stairs are floor
                // tiles (drawn by the floor cast) and impassable floor hazards
                // are floor surfaces — neither is an entity.
                switch (tile)
                {
                    case TileCode.Chest:
                        bool opened = state.OpenedChests.Contains(key);
                        texture = opened ? _openedChestTexture : _chestTexture;
                        scale = 0.52f;
                        break;

                    case TileCode.Teleport:
                        texture = _teleportTexture;
                        scale = 0.60f;
                        breathing = true;
                        break;

                    case TileCode.MonsterSpawn:
                    case TileCode.QuestTrigger:
                        texture = raw == TileCode.QuestTrigger
                            ? ResolveMonsterTexture(runner, x, y) ?? _questTexture
                            : ResolveMonsterTexture(runner, x, y) ?? _monsterTexture;
                        scale = 0.82f;
                        breathing = true;
                        break;

                    case TileCode.PointOfInterest:
                        texture = _poiMarkerTexture ?? _poiFallbackTexture;
                        scale = 0.74f;
                        breathing = true;
                        break;

                    case TileCode.Exit:
                        texture = _exitTexture;
                        scale = 0.68f;
                        break;

                    case TileCode.Decor:
                        texture = DecorTexture(x, y);
                        scale = 0.72f;
                        break;
                }

                if (texture is null)
                {
                    continue;
                }

                float rx = x + 0.5f - _camX;
                float ry = y + 0.5f - _camY;
                _billboards.Add(new Billboard
                {
                    CellX = x,
                    CellY = y,
                    Texture = texture,
                    Scale = scale,
                    Tint = tint,
                    Breathing = breathing,
                    Seed = x * 1.7f + y * 2.3f,
                    Distance = rx * rx + ry * ry,
                });
            }
        }

        // Far → near so nearer sprites overlay farther ones.
        _billboards.Sort(static (a, b) => b.Distance.CompareTo(a.Distance));

        float invDet = 1f / (planeX * dirY - dirX * planeY);
        float verticalOffset = CurrentVerticalOffset();
        float halfW = view.Width * 0.5f;
        float halfH = view.Height * 0.5f;

        foreach (Billboard billboard in _billboards)
        {
            float rx = billboard.CellX + 0.5f - _camX;
            float ry = billboard.CellY + 0.5f - _camY;
            float transformX = invDet * (dirY * rx - dirX * ry);
            float transformY = invDet * (-planeY * rx + planeX * ry);
            if (transformY <= 0.20f)
            {
                continue;
            }

            Texture2D texture = billboard.Texture;
            float screenX = view.X + halfW * (1f + transformX / transformY);
            float wallHeight = view.Height / transformY;
            float spriteHeight = wallHeight * billboard.Scale;
            float spriteWidth = spriteHeight * ((float)texture.Width / texture.Height);
            float breath = billboard.Breathing
                ? MathF.Sin(_animPhase * 2.1f + billboard.Seed) * MathF.Min(4f, wallHeight * 0.02f)
                : 0f;
            float floorLine = view.Y + halfH + wallHeight * 0.5f + verticalOffset + breath;

            float rawLeft = screenX - spriteWidth * 0.5f;
            float rawRight = rawLeft + spriteWidth;
            float rawTop = floorLine - spriteHeight;
            float rawBottom = floorLine;

            int startX = Math.Max(view.Left, (int)MathF.Floor(rawLeft));
            int endX = Math.Min(view.Right, (int)MathF.Ceiling(rawRight));
            if (endX <= startX)
            {
                continue;
            }

            int destTop = (int)MathF.Floor(MathF.Max(rawTop, view.Top));
            int destBottom = (int)MathF.Ceiling(MathF.Min(rawBottom, view.Bottom));
            if (destBottom <= destTop)
            {
                continue;
            }

            float srcTopFrac = Math.Clamp((destTop - rawTop) / spriteHeight, 0f, 1f);
            float srcBottomFrac = Math.Clamp((destBottom - rawTop) / spriteHeight, 0f, 1f);
            int srcY = (int)MathF.Floor(srcTopFrac * texture.Height);
            int srcBottom = (int)MathF.Ceiling(srcBottomFrac * texture.Height);
            srcY = Math.Clamp(srcY, 0, texture.Height - 1);
            int srcH = Math.Max(1, Math.Min(srcBottom, texture.Height) - srcY);

            Color tint = MultiplyColor(billboard.Tint, BillboardFogTint(transformY));

            int runStart = -1;
            float widthSpan = rawRight - rawLeft;
            for (int px = startX; px <= endX; px++)
            {
                bool visible = false;
                if (px < endX)
                {
                    int localX = px - view.X;
                    if (localX >= 0 && localX < zbufWidth && localX < view.Width)
                    {
                        visible = transformY < _zBuffer[localX];
                    }
                }

                if (visible)
                {
                    if (runStart < 0)
                    {
                        runStart = px;
                    }
                }
                else if (runStart >= 0)
                {
                    DrawBillboardRun(
                        batch, texture, runStart, px, rawLeft, widthSpan,
                        destTop, destBottom, srcY, srcH, tint);
                    runStart = -1;
                }
            }
        }
    }

    private static void DrawBillboardRun(
        SpriteBatch batch,
        Texture2D texture,
        int runStart,
        int runEnd,
        float rawLeft,
        float widthSpan,
        int destTop,
        int destBottom,
        int srcY,
        int srcH,
        Color tint)
    {
        int destW = runEnd - runStart;
        if (destW <= 0 || destBottom <= destTop)
        {
            return;
        }

        float u0 = (runStart - rawLeft) / widthSpan;
        float u1 = (runEnd - rawLeft) / widthSpan;
        int srcX = Math.Clamp((int)MathF.Floor(u0 * texture.Width), 0, texture.Width - 1);
        int srcRight = Math.Clamp((int)MathF.Ceiling(u1 * texture.Width), srcX + 1, texture.Width);
        batch.Draw(
            texture,
            new Rectangle(runStart, destTop, destW, destBottom - destTop),
            new Rectangle(srcX, srcY, srcRight - srcX, srcH),
            tint);
    }

    private void DrawMotes(SpriteBatch batch, Rectangle view)
    {
        if (_motes.Length == 0)
        {
            return;
        }

        foreach (Mote mote in _motes)
        {
            float pulse = 0.65f + 0.35f * MathF.Sin(_animPhase * 1.8f + mote.Phase);
            float alpha = mote.Alpha * pulse;
            if (alpha <= 0.01f)
            {
                continue;
            }

            int x = view.X + (int)(mote.X * view.Width);
            int y = view.Y + (int)(mote.Y * view.Height);
            if (x < view.Left || x >= view.Right || y < view.Top || y >= view.Bottom)
            {
                continue;
            }

            int size = Math.Max(1, (int)MathF.Round(mote.Radius));
            batch.Draw(
                _white,
                new Rectangle(x, y, size, size),
                new Color(180, 240, 220) * alpha);
        }
    }

    private void DrawVignette(SpriteBatch batch, Rectangle view)
    {
        Color edge = Color.Black * 0.25f;
        const int bandY = 22;
        const int bandX = 22;
        int yBand = Math.Min(bandY, view.Height / 4);
        int xBand = Math.Min(bandX, view.Width / 4);
        if (yBand > 0)
        {
            batch.Draw(_white, new Rectangle(view.X, view.Y, view.Width, yBand), edge);
            batch.Draw(_white, new Rectangle(view.X, view.Bottom - yBand, view.Width, yBand), Color.Black * 0.34f);
        }

        if (xBand > 0)
        {
            batch.Draw(_white, new Rectangle(view.X, view.Y, xBand, view.Height), edge);
            batch.Draw(_white, new Rectangle(view.Right - xBand, view.Y, xBand, view.Height), edge);
        }
    }

    // ---- State-aware helpers (shared with the old view contract) ----

    private static TileCode RenderedTile(TileCode tile, string cellKey, DungeonState state) => tile switch
    {
        TileCode.LockedDoor when state.UnlockedDoors.Contains(cellKey) => TileCode.Door,
        TileCode.MonsterSpawn or TileCode.QuestTrigger or TileCode.PointOfInterest
            when state.ClearedCells.Contains(cellKey) => TileCode.Floor,
        _ => tile,
    };

    private Texture2D? ResolveMonsterTexture(DungeonRunner runner, int x, int y)
    {
        try
        {
            string partyId = runner.ResolveMonsterPartyId(x, y);
            if (partyId != "unknown" && !partyId.StartsWith("boss_", StringComparison.Ordinal))
            {
                ThemeDef theme = ThemeCatalog.ById(_themeId);
                foreach (ThemeBand band in theme.Bands)
                {
                    foreach (PartyDef party in band.Parties)
                    {
                        if (party.Id == partyId && party.Species.Count > 0)
                        {
                            string key = MonsterArtMap.ArtKeyForSpecies(_themeId, party.Species[0]);
                            if (_monsterArt.TryGetValue(key, out Texture2D? texture))
                            {
                                return texture;
                            }
                        }
                    }
                }
            }
        }
        catch (Exception)
        {
            // Fall through to the theme's first art key / generated fallback.
        }

        return _fallbackMonsterArt;
    }

    private Texture2D DecorTexture(int x, int y)
    {
        if (_decor.Length == 0)
        {
            return _decorFallbackTexture;
        }

        return _decor[(x * 31 + y * 17) % _decor.Length];
    }

    private float CurrentVerticalOffset()
    {
        float bob = MathF.Sin(_stepBob * MathF.PI) * BobPixels;
        float bump = MathF.Sin(_bump * 18f) * BumpPixels * _bump;
        return bob + bump;
    }

    private static float AngleFor(Direction facing) => facing switch
    {
        Direction.North => -MathF.PI / 2f,
        Direction.East => 0f,
        Direction.South => MathF.PI / 2f,
        Direction.West => MathF.PI,
        _ => 0f,
    };

    private static Color WallTint(bool locked, int side, float dist)
    {
        float r = 1f;
        float g = 1f;
        float b = 1f;
        if (locked)
        {
            r *= LockedFallbackColor.R / 255f;
            g *= LockedFallbackColor.G / 255f;
            b *= LockedFallbackColor.B / 255f;
        }

        if (side == 1)
        {
            r *= SideShade;
            g *= SideShade;
            b *= SideShade;
        }

        float fog = MathF.Min(MaxFog, dist * FogPerTile + (side == 1 ? 0.04f : 0f));
        float inv = 1f - fog;
        float fr = FogColor.R / 255f;
        float fg = FogColor.G / 255f;
        float fb = FogColor.B / 255f;
        // Multiplicative tint approximation of the prototype's fog overlay:
        // distant textured columns fade toward the dark teal (the texture
        // detail darkens with them rather than receiving a per-column overlay
        // draw, keeping wall cost to ONE draw per column).
        r = r * inv + fr * fog;
        g = g * inv + fg * fog;
        b = b * inv + fb * fog;
        return new Color(
            (byte)Math.Clamp(MathF.Round(r * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(g * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(b * 255f), 0f, 255f));
    }

    private static Color ApplyFog(Color baseColor, float shade, float dist)
    {
        float fog = MathF.Min(MaxFog, dist * FogPerTile);
        float inv = 1f - fog;
        float r = baseColor.R * shade;
        float g = baseColor.G * shade;
        float b = baseColor.B * shade;
        return new Color(
            (byte)Math.Clamp(MathF.Round(r * inv + FogColor.R * fog), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(g * inv + FogColor.G * fog), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(b * inv + FogColor.B * fog), 0f, 255f));
    }

    private static Color BillboardFogTint(float dist)
    {
        float fog = MathF.Min(0.78f, dist * FogPerTile);
        // Gently darken/cool the sprite with distance while keeping detail.
        float r = 1f * (1f - fog) + 0.28f * fog;
        float g = 1f * (1f - fog) + 0.40f * fog;
        float b = 1f * (1f - fog) + 0.46f * fog;
        return new Color(
            (byte)Math.Clamp(MathF.Round(r * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(g * 255f), 0f, 255f),
            (byte)Math.Clamp(MathF.Round(b * 255f), 0f, 255f));
    }

    private static Color MultiplyColor(Color a, Color b) =>
        new(
            (byte)(a.R * b.R / 255),
            (byte)(a.G * b.G / 255),
            (byte)(a.B * b.B / 255),
            (byte)(a.A * b.A / 255));

    // ---- Deterministic motes ----

    private void InitMotes()
    {
        _motes = new Mote[MoteCount];
        uint state = 0x9E3779B9u;
        float NextFloat()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (state & 0xFFFFFF) / (float)0x1000000;
        }

        for (int i = 0; i < MoteCount; i++)
        {
            _motes[i] = new Mote
            {
                X = NextFloat(),
                Y = NextFloat(),
                Vx = (NextFloat() - 0.5f) * 0.0012f,
                Vy = -0.0003f - NextFloat() * 0.0008f,
                Radius = 1f + NextFloat() * 2f,
                Alpha = 0.2f + NextFloat() * 0.4f,
                Phase = NextFloat() * MathF.PI * 2f,
            };
        }
    }

    // ---- Generated billboard fallback textures (LoadContent only) ----

    private void CreateBillboardFallbacks(GraphicsDevice graphicsDevice)
    {
        _chestTexture = CreateChestTexture(graphicsDevice, opened: false);
        _openedChestTexture = CreateChestTexture(graphicsDevice, opened: true);
        _teleportTexture = CreateOrbTexture(graphicsDevice, new Color(150, 30, 170), new Color(224, 64, 251), new Color(255, 220, 255));
        _exitTexture = CreatePortalTexture(graphicsDevice, new Color(130, 200, 50), new Color(45, 80, 18), new Color(240, 255, 180));
        _questTexture = CreateOrbTexture(graphicsDevice, new Color(170, 130, 20), new Color(246, 213, 127), new Color(255, 248, 200));
        _poiFallbackTexture = CreatePoiMarkerTexture(graphicsDevice);
        _monsterTexture = CreateMonsterFallback(graphicsDevice);
        _decorFallbackTexture = CreateOrbTexture(graphicsDevice, new Color(70, 85, 95), new Color(120, 140, 150), new Color(180, 200, 210));
    }

    private static Texture2D CreateChestTexture(GraphicsDevice gd, bool opened)
    {
        const int size = 32;
        Color[] px = new Color[size * size];
        Color outline = new(28, 18, 10);
        Color wood = new(125, 78, 35);
        Color darkWood = new(70, 42, 20);
        Color band = new(197, 155, 79);
        Color lockColor = new(246, 213, 127);

        if (!opened)
        {
            FillRect(px, size, 4, 9, 24, 18, outline);
            FillRect(px, size, 6, 11, 20, 14, wood);
            FillRect(px, size, 6, 15, 20, 2, darkWood);
            FillRect(px, size, 10, 11, 2, 14, band);
            FillRect(px, size, 20, 11, 2, 14, band);
            FillRect(px, size, 14, 15, 4, 5, lockColor);
            FillRect(px, size, 4, 25, 3, 3, outline);
            FillRect(px, size, 25, 25, 3, 3, outline);
        }
        else
        {
            FillRect(px, size, 4, 8, 24, 20, outline);
            FillRect(px, size, 6, 10, 20, 8, new Color(14, 12, 12));
            FillRect(px, size, 6, 18, 20, 8, wood);
            FillRect(px, size, 6, 18, 20, 2, band);
            FillRect(px, size, 10, 20, 2, 6, band);
            FillRect(px, size, 20, 20, 2, 6, band);
            FillRect(px, size, 14, 20, 4, 4, lockColor);
            FillRect(px, size, 4, 26, 3, 3, outline);
            FillRect(px, size, 25, 26, 3, 3, outline);
        }

        return NewTexture(gd, size, size, px);
    }

    private static Texture2D CreateOrbTexture(GraphicsDevice gd, Color edge, Color mid, Color core)
    {
        const int size = 32;
        Color[] px = new Color[size * size];
        float c = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x - c) / 11f;
                float dy = (y - c) / 13f;
                float d = dx * dx + dy * dy;
                if (d <= 1f)
                {
                    px[y * size + x] = d > 0.72f ? edge : d > 0.28f ? mid : core;
                }
            }
        }

        return NewTexture(gd, size, size, px);
    }

    private static Texture2D CreatePortalTexture(GraphicsDevice gd, Color border, Color inner, Color beam)
    {
        const int size = 32;
        Color[] px = new Color[size * size];
        FillRect(px, size, 4, 5, 24, 23, border);
        FillRect(px, size, 7, 8, 18, 20, inner);
        FillRect(px, size, 15, 10, 2, 18, beam);
        FillRect(px, size, 12, 8, 8, 2, beam);
        // Cut the top corners to give the doorway an arch silhouette.
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4 - i; j++)
            {
                px[(5 + j) * size + (4 + i)] = Color.Transparent;
                px[(5 + j) * size + (27 - i)] = Color.Transparent;
            }
        }

        return NewTexture(gd, size, size, px);
    }

    private static Texture2D CreatePoiMarkerTexture(GraphicsDevice gd)
    {
        const int size = 32;
        Color[] px = new Color[size * size];
        Color outline = new(44, 18, 74);
        Color rim = new(156, 96, 255);
        Color core = new(246, 213, 127);
        // Diamond marker with an exclamation-like vertical bar.
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int d = Math.Abs(x - 15) + Math.Abs(y - 15);
                if (d <= 12) px[y * size + x] = outline;
                if (d <= 10) px[y * size + x] = rim;
                if (d <= 7) px[y * size + x] = core;
            }
        }
        FillRect(px, size, 14, 9, 4, 10, outline);
        FillRect(px, size, 14, 21, 4, 4, outline);
        return NewTexture(gd, size, size, px);
    }

    private static Texture2D CreateMonsterFallback(GraphicsDevice gd)
    {
        const int size = 32;
        Color[] px = new Color[size * size];
        Color outline = new(66, 16, 16);
        Color body = new(160, 40, 40);
        Color eye = new(246, 213, 127);

        // Horned torso + head silhouette.
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float bdx = (x - 15.5f) / 10f;
                float bdy = (y - 20.5f) / 10f;
                float hdx = (x - 15.5f) / 7f;
                float hdy = (y - 10.5f) / 6f;
                bool bodyIn = bdx * bdx + bdy * bdy <= 1f;
                bool headIn = hdx * hdx + hdy * hdy <= 1f;
                bool hornL = y < 10 && MathF.Abs(x - (6 + y * 0.5f)) < 1.6f;
                bool hornR = y < 10 && MathF.Abs(x - (25 - y * 0.5f)) < 1.6f;
                if (bodyIn || headIn || hornL || hornR)
                {
                    bool edge = (bodyIn && (bdx * bdx + bdy * bdy) > 0.82f)
                        || (headIn && (hdx * hdx + hdy * hdy) > 0.78f);
                    px[y * size + x] = edge ? outline : body;
                }
            }
        }

        FillRect(px, size, 11, 9, 3, 3, eye);
        FillRect(px, size, 18, 9, 3, 3, eye);
        FillRect(px, size, 13, 20, 6, 2, outline);
        return NewTexture(gd, size, size, px);
    }

    private static void FillRect(Color[] pixels, int canvasSize, int x, int y, int w, int h, Color color)
    {
        int x0 = Math.Max(0, x);
        int y0 = Math.Max(0, y);
        int x1 = Math.Min(canvasSize, x + w);
        int y1 = Math.Min(canvasSize, y + h);
        for (int py = y0; py < y1; py++)
        {
            int row = py * canvasSize;
            for (int px = x0; px < x1; px++)
            {
                pixels[row + px] = color;
            }
        }
    }

    private static Texture2D NewTexture(GraphicsDevice graphicsDevice, int width, int height, Color[] pixels)
    {
        Texture2D texture = new(graphicsDevice, width, height);
        texture.SetData(pixels);
        return texture;
    }
}
