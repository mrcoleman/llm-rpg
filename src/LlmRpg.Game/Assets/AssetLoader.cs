using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Media;

namespace LlmRpg.Game.Assets;

/// <summary>
/// M7 T4.1 (D2/D3) — the plain-file asset loader: the Game-side counterpart
/// to Core's <c>AssetManifestLoader</c>. Resolves repo-relative paths under
/// the assets root (the repo <c>assets/</c> tree the csproj <c>CopyGameAssets</c>
/// target stages beside the binary) and loads plain files:
/// <see cref="Texture2D.FromStream(GraphicsDevice, Stream)"/> for PNG art,
/// <see cref="SoundEffect.FromStream(Stream)"/> for SFX, and <c>Song.FromUri</c>
/// for the static <see cref="MediaPlayer"/>'s music/ambience loops.
/// <b>Never throws on a missing file</b> (rule 9): an absent file returns
/// <c>null</c> + records the caller-facing path in <see cref="Missing"/> (the
/// caller's placeholder path stays green; the list is the smoke evidence).
/// It throws only on contract violations (a wrong extension for the loader
/// kind, a path escaping the root, a texture load before the
/// <see cref="GraphicsDevice"/> is assigned).
/// </summary>
/// <remarks>
/// <para>
/// <b>Loads happen in scene <c>LoadContent</c> ONLY</b> (the host contract —
/// never Update/Draw): the host constructs ONE loader (<see cref="DefaultRoot"/>),
/// assigns <see cref="GraphicsDevice"/> in its LoadContent, and the scenes
/// pull through it (the T4.2–T4.8 wiring).
/// </para>
/// <para>
/// <b>Music-loop reconciliation (rule 0, against the §5 sketch — TWO
/// reconciliations, both empirical on MonoGame 3.8.6.1 DesktopGL):</b>
/// (1) the sketch's <c>MediaPlayer?</c> return predates the DesktopGL
/// reality — <see cref="MediaPlayer"/> is a STATIC queue API (no instance,
/// no <c>FromStream</c>); the track object is a <see cref="Song"/> via
/// <c>Song.FromUri</c>. Playback contract: <see cref="MediaPlayer.IsRepeating"/>
/// = true for looping + <see cref="MediaPlayer.Play(Song)"/>; stop =
/// <see cref="MediaPlayer.Stop"/>. (2) <b>The loop whitelist is OGG-only:</b>
/// DesktopGL's Song pipeline is NVorbis and <c>Song.FromUri</c> OPENS +
/// DECODES the file eagerly (T4.1 probe: a missing file throws
/// FileNotFoundException; a WAV throws "Could not load the specified
/// container"; a plain-path URI's OriginalString is the file path — a
/// "file://" prefix is mangled downstream). So a present .wav/.mp3 is a
/// contract ArgumentException here, never a silent null — the D3 fallback
/// for the manifest's WAV loops is <see cref="LoadSfx"/> +
/// <c>SoundEffectInstance.IsLooped</c> (WAV decode verified headless at
/// T4.1; the T4.3 verdict: WAV loops STAY WAV through SoundEffect +
/// IsLooped — no conversion; OGG → Song/MediaPlayer is the streaming
/// alternative, and MP3 is inert on DesktopGL because SoundEffect
/// .FromStream is WAV-only — "not a wave file").
/// </para>
/// </remarks>
public sealed class AssetLoader
{
    // ---- Tunables — ONE constants block (the extension whitelists; D2/README:
    // the loader checks format (extension), never pixel dimensions) ----

    /// <summary>The texture whitelist — the manifest ships PNG only.</summary>
    private static readonly string[] TextureExtensions = [".png"];

    /// <summary>The SFX whitelist — WAV/MP3 (D3; the manifest ships WAV; SoundEffect.FromStream decodes WAV headlessly — T4.1 probe). MP3 is INERT on DesktopGL: the whitelist admits .mp3 but SoundEffect.FromStream is WAV-only (throws "not a wave file", T4.3 empirical) — a caller degrades that throw to silence; v1 ships no SFX kind and the theme loops load .wav only.</summary>
    private static readonly string[] SfxExtensions = [".wav", ".mp3"];

    /// <summary>The music-loop whitelist — OGG ONLY (empirical, T4.1 probe): DesktopGL's Song pipeline is NVorbis and Song.FromUri opens + decodes eagerly, so a WAV/MP3 can never become a Song; those loops go through <see cref="LoadSfx"/> + <c>SoundEffectInstance.IsLooped</c> (the D3 fallback — T4.3 verdict: WAV loops stay WAV, no conversion; OGG via this whitelist is the streaming alternative).</summary>
    private static readonly string[] MusicLoopExtensions = [".ogg"];

    private string _assetsRoot;
    private readonly List<string> _missing = [];

    /// <summary>
    /// Constructs the loader over the assets root — no IO beyond storing the
    /// root (resolution happens per load, so a newly dropped file is picked up
    /// on the next launch with no reconfiguration — D1's drop-in workflow).
    /// </summary>
    /// <param name="assetsRoot">The absolute assets directory (normally <see cref="DefaultRoot"/>).</param>
    /// <exception cref="ArgumentException"><paramref name="assetsRoot"/> is null/whitespace.</exception>
    public AssetLoader(string assetsRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetsRoot);
        _assetsRoot = Path.GetFullPath(assetsRoot);
    }

    /// <summary>The default root: the active theme pack's <c>assets/</c> folder.</summary>
    public static string DefaultRoot => LlmRpg.Core.Themes.ThemePackRegistry.Current.AssetsRoot;

    /// <summary>The resolved assets root (pack assets dir). Switching packs swaps this root.</summary>
    public string Root
    {
        get => _assetsRoot;
        set
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(value);
            string full = Path.GetFullPath(value);
            if (!string.Equals(full, _assetsRoot, StringComparison.Ordinal))
            {
                _assetsRoot = full;
                _missing.Clear();
            }
        }
    }

    /// <summary>
    /// The <see cref="GraphicsDevice"/> for texture loads — the host/scene
    /// assigns it ONCE in LoadContent (the device is in hand there). A
    /// <see cref="LoadTexture"/> of an EXISTING file before assignment throws
    /// <see cref="InvalidOperationException"/> (the programmer error — the
    /// missing-file path never needs the device).
    /// </summary>
    public GraphicsDevice? GraphicsDevice { get; set; }

    /// <summary>
    /// The loaded-but-absent log: the caller-facing repo-relative paths, in
    /// load order (duplicates allowed — a log, not a set; the §5 sketch's
    /// smoke evidence).
    /// </summary>
    public IReadOnlyList<string> Missing => _missing;

    /// <summary>
    /// Loads a PNG texture from the assets root. Absent → <c>null</c> + a
    /// <see cref="Missing"/> record (the placeholder path stays green).
    /// Present → <see cref="Texture2D.FromStream(GraphicsDevice, Stream)"/>
    /// (needs the <see cref="GraphicsDevice"/> — LoadContent only).
    /// </summary>
    /// <param name="repoRelativePath">The repo-relative path (e.g. <c>"themes/crypt/wall_01.png"</c>).</param>
    /// <returns>The texture, or null when absent (recorded in <see cref="Missing"/>).</returns>
    /// <exception cref="ArgumentException">The extension is not whitelisted, or the path escapes the root.</exception>
    /// <exception cref="InvalidOperationException">The file exists but <see cref="GraphicsDevice"/> was never assigned.</exception>
    public Texture2D? LoadTexture(string repoRelativePath)
    {
        string? path = Resolve(repoRelativePath, TextureExtensions, "texture");
        if (path is null)
        {
            return null;
        }

        GraphicsDevice device = GraphicsDevice
            ?? throw new InvalidOperationException(
                "GraphicsDevice not set — assign AssetLoader.GraphicsDevice in LoadContent before texture loads (Texture2D.FromStream requires it).");

        using FileStream stream = File.OpenRead(path);
        Texture2D texture = Texture2D.FromStream(device, stream);
        PremultiplyAlpha(texture);
        return texture;
    }

    /// <summary>
    /// MonoGame's DesktopGL <see cref="Texture2D.FromStream(GraphicsDevice, Stream)"/>
    /// leaves PNG pixels as straight (non-premultiplied) RGBA, while the
    /// scenes' SpriteBatch uses <see cref="BlendState.AlphaBlend"/> (which
    /// expects premultiplied alpha — One / InverseSourceAlpha). Transparent
    /// qwen-image portraits carry near-zero alpha over high-chroma RGB, so
    /// without premultiplication the hidden background paints as a solid
    /// colour (the purple frames bug). Premultiply RGB by A once at load;
    /// opaque (A == 255) images are left byte-identical. LoadContent-only
    /// cost (once per texture, cached by the scenes).
    /// </summary>
    private static void PremultiplyAlpha(Texture2D texture)
    {
        Color[] pixels = new Color[texture.Width * texture.Height];
        texture.GetData(pixels);
        bool changed = false;
        for (int i = 0; i < pixels.Length; i++)
        {
            Color c = pixels[i];
            if (c.A == 255)
            {
                continue;
            }

            changed = true;
            int a = c.A;
            pixels[i] = new Color(
                (byte)((c.R * a + 127) / 255),
                (byte)((c.G * a + 127) / 255),
                (byte)((c.B * a + 127) / 255),
                c.A);
        }

        if (changed)
        {
            texture.SetData(pixels);
        }
    }

    /// <summary>
    /// Loads an SFX <see cref="SoundEffect"/> (WAV/MP3 — no device needed;
    /// WAV decode verified headless at T4.1). Also the source for the D3
    /// loop fallback: <c>SoundEffect.CreateInstance()</c> +
    /// <c>SoundEffectInstance.IsLooped</c> for the manifest's WAV ambience/
    /// music loops (T4.3 owns the verdict). Absent → <c>null</c> + a
    /// <see cref="Missing"/> record (silence).
    /// </summary>
    /// <param name="repoRelativePath">The repo-relative path.</param>
    /// <returns>The sound effect, or null when absent (recorded in <see cref="Missing"/>).</returns>
    /// <exception cref="ArgumentException">The extension is not whitelisted, or the path escapes the root.</exception>
    public SoundEffect? LoadSfx(string repoRelativePath)
    {
        string? path = Resolve(repoRelativePath, SfxExtensions, "sfx");
        if (path is null)
        {
            return null;
        }

        using FileStream stream = File.OpenRead(path);
        return SoundEffect.FromStream(stream);
    }

    /// <summary>
    /// Loads a music/ambience loop track (<b>OGG only</b> — DesktopGL's Song
    /// pipeline is NVorbis; empirical T4.1 probe, see the type remarks) for
    /// the static <see cref="MediaPlayer"/> — the playback contract lives in
    /// the type remarks (<see cref="MediaPlayer.IsRepeating"/> +
    /// <see cref="MediaPlayer.Play(Song)"/>; stop =
    /// <see cref="MediaPlayer.Stop"/>). The returned <see cref="Song"/> is
    /// already opened + decoded (eager <c>Song.FromUri</c>) and is
    /// <see cref="IDisposable"/> — the caller (T4.3/T4.8) owns its lifecycle.
    /// Absent → <c>null</c> + a <see cref="Missing"/> record (silence).
    /// </summary>
    /// <param name="repoRelativePath">The repo-relative path (e.g. <c>"themes/crypt/music.ogg"</c>).</param>
    /// <returns>The song, or null when absent (recorded in <see cref="Missing"/>).</returns>
    /// <exception cref="ArgumentException">The extension is not whitelisted (a present .wav/.mp3 is a contract error here — use <see cref="LoadSfx"/> + <c>SoundEffectInstance.IsLooped</c>), or the path escapes the root.</exception>
    public Song? LoadMusicLoop(string repoRelativePath)
    {
        string? path = Resolve(repoRelativePath, MusicLoopExtensions, "music loop");
        if (path is null)
        {
            return null;
        }

        // Song.FromUri feeds uri.OriginalString STRAIGHT to the file open
        // (empirical, MonoGame 3.8.6.1 DesktopGL) — the plain absolute path
        // is the well-formed form; a "file://" prefix is mangled downstream
        // (the T4.1 probe's original failure). UriKind.RelativeOrAbsolute
        // keeps a bare "/…" path intact (a plain-path Uri is "relative" to
        // .NET — FromUri never touches IsFile, only OriginalString).
        // Windows-host caveat (future): a "C:\…" path may parse as scheme
        // "c" — the game is Linux-only for now (the csproj's native-libs note).
        Uri uri = new(path, UriKind.RelativeOrAbsolute);
        return Song.FromUri(Path.GetFileName(path), uri);
    }

    /// <summary>
    /// The shared resolve: validates the extension against the whitelist,
    /// resolves under the root (escape-guarded), and checks presence — absent
    /// records the caller-facing path and returns null; present returns the
    /// absolute path. Contract violations throw <see cref="ArgumentException"/>
    /// (the programmer error — the manifest schema is Core's loader job; this
    /// guard is the direct-caller belt-and-braces).
    /// </summary>
    private string? Resolve(string repoRelativePath, string[] allowedExtensions, string kindLabel)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRelativePath);

        string extension = Path.GetExtension(repoRelativePath).ToLowerInvariant();
        if (!allowedExtensions.Contains(extension))
        {
            throw new ArgumentException(
                $"{kindLabel} path '{repoRelativePath}' has extension '{extension}' — expected one of: {string.Join(", ", allowedExtensions)}.",
                nameof(repoRelativePath));
        }

        string root = Path.GetFullPath(_assetsRoot);
        string full = Path.GetFullPath(Path.Combine(root, repoRelativePath));
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"{kindLabel} path '{repoRelativePath}' escapes the assets root.",
                nameof(repoRelativePath));
        }

        if (!File.Exists(full))
        {
            _missing.Add(repoRelativePath);
            return null;
        }

        return full;
    }
}
