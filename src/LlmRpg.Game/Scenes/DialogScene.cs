using LlmRpg.Core.Actions;
using LlmRpg.Core.Assets;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;
using LlmRpg.Game.Assets;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using LlmRpg.Inference;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

/// <summary>
/// Pre-generated dialogue presentation scene. Selecting an NPC immediately
/// plays their current scripted dialogue (no topic menu, no free text, no
/// runtime model); Enter/Space pages through the text and closes, Esc closes.
/// Point-of-interest scenes use the same presentation with an optional close
/// callback (DiveScene then starts the encounter or resolves the POI).
/// </summary>
public sealed class DialogScene : ITownScene
{
    private const int Margin = 16;
    private const int HeaderHeight = 36;
    private const int HeaderGap = 8;
    private const int BodyGapX = 12;
    private const int PortraitWidth = 190;
    private const int EstimatedLineHeight = 22;
    private const int NameplatePadding = 6;
    private const int NameplateAlpha = 168;
    private const float InitialScale = 2.5f;
    private const int InitialGap = 12;
    private const int RoleGap = 4;
    private static string HintText => Loc.Get("Dialog_Hint");
    private static readonly Color BackgroundColor = new(24, 22, 20);
    private static readonly Dictionary<string, Texture2D?> _portraitArtCache = [];

    private readonly TownGame _host;
    private readonly string? _npcKey;
    private readonly string? _backdropPath;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private readonly NpcProfile? _profile;
    private readonly string _speakerName;
    private readonly string? _speakerRole;
    private readonly string? _campaignId;
    private readonly CampaignScript _script;
    private readonly StoryArcFile _arc;
    private readonly WorldState _world;
    private readonly InventoryFile _inventory;
    private readonly DialogueSelection? _selection;
    private readonly IReadOnlyList<string> _paragraphs;
    private readonly IReadOnlyList<GameAction>? _poiEvents;
    private readonly Action? _onClosed;

    private readonly int _band;
    private readonly Rectangle _portraitBounds;
    private readonly Rectangle _textBounds;
    private readonly HeaderBar _header;
    private readonly HintStrip _hint;

    private readonly List<string> _wrapped = [];
    private readonly int _lineCapacity;
    private int _page;
    private bool _closed;
    private bool _inputArmed;
    private KeyboardState _previousKeyboard = new();
    private Texture2D _whiteTexture = null!;
    private Texture2D? _portraitArt;

    public bool ExitRequested => false;

    /// <summary>NPC dialogue: selects the current scripted dialogue for the NPC.</summary>
    public DialogScene(TownGame host, string npcId, string? backdropPath = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(npcId);
        _host = host;
        _npcKey = npcId;
        _backdropPath = backdropPath;

        TownState state = host.TownState;
        _campaignId = state.CampaignId ?? throw new InvalidOperationException("TownState.CampaignId is null.");
        CampaignMeta meta = state.Meta ?? throw new InvalidOperationException("TownState.Meta is null.");
        _inventory = state.Inventory ?? throw new InvalidOperationException("TownState.Inventory is null.");
        _world = state.World ?? throw new InvalidOperationException("TownState.World is null.");
        _arc = state.Arc ?? throw new InvalidOperationException("TownState.Arc is null.");
        _script = state.Script ?? throw new InvalidOperationException("TownState.Script is null — script.json missing.");

        _profile = FindProfile(host.Roster, npcId)
            ?? throw new InvalidOperationException($"npcId '{npcId}' is not in host.Roster.");
        _speakerName = _profile.Name;
        _speakerRole = _profile.Role;

        _selection = ScriptOps.SelectDialogue(_script, _world, npcId);
        _paragraphs = _selection?.Paragraphs is { Count: > 0 }
            ? _selection.Paragraphs
            : [_profile.CannedLines.FirstOrDefault() ?? Loc.Get("Dialog_Ellipsis")];

        (_band, _portraitBounds, _textBounds, _header, _hint, _lineCapacity) = BuildLayout(host, meta, _inventory, _paragraphs);
        BuildWrapped(_textBounds);
    }

    /// <summary>Point-of-interest / arbitrary scripted dialogue scene.</summary>
    public DialogScene(
        TownGame host,
        string title,
        IReadOnlyList<string> paragraphs,
        Action? onClosed,
        string? backdropPath = null,
        IReadOnlyList<GameAction>? events = null)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
        _backdropPath = backdropPath;
        _speakerName = title;
        _speakerRole = null;
        _paragraphs = paragraphs.Count > 0 ? paragraphs : [Loc.Get("Dialog_Ellipsis")];
        _poiEvents = events;
        _onClosed = onClosed;

        TownState state = host.TownState;
        _campaignId = state.CampaignId ?? throw new InvalidOperationException("TownState.CampaignId is null.");
        CampaignMeta meta = state.Meta ?? throw new InvalidOperationException("TownState.Meta is null.");
        _inventory = state.Inventory ?? throw new InvalidOperationException("TownState.Inventory is null.");
        _world = state.World ?? throw new InvalidOperationException("TownState.World is null.");
        _arc = state.Arc ?? throw new InvalidOperationException("TownState.Arc is null.");
        _script = state.Script ?? throw new InvalidOperationException("TownState.Script is null — script.json missing.");

        (_band, _portraitBounds, _textBounds, _header, _hint, _lineCapacity) = BuildLayout(host, meta, _inventory, _paragraphs);
        BuildWrapped(_textBounds);
    }

    private static (int Band, Rectangle Portrait, Rectangle Text, HeaderBar Header, HintStrip Hint, int Capacity) BuildLayout(
        TownGame host, CampaignMeta meta, InventoryFile inventory, IReadOnlyList<string> paragraphs)
    {
        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        int band = (int)Math.Ceiling(lineHeight);
        int bodyTop = Margin + HeaderHeight + HeaderGap;
        int bodyBottom = VirtualScreen.Height - Margin - band - 6;
        int bodyHeight = Math.Max(band, bodyBottom - bodyTop);
        Rectangle portrait = new(Margin, bodyTop, PortraitWidth, bodyHeight);
        int textX = Margin + PortraitWidth + BodyGapX;
        Rectangle text = new(textX, bodyTop, VirtualScreen.Width - Margin - textX, bodyHeight);
        var header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            meta.Day, meta.Time, inventory.Gold, inventory.AmberShards);
        var hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);
        int capacity = Math.Max(1, (int)Math.Floor((text.Height - 2 * UiKit.Padding) / lineHeight));
        return (band, portrait, text, header, hint, capacity);
    }

    private void BuildWrapped(Rectangle textBounds)
    {
        SpriteFont? font = _host.Font;
        if (font is null) return;
        float maxWidth = textBounds.Width - 2 * UiKit.Padding;
        foreach (string paragraph in _paragraphs)
        {
            foreach (string line in WrapLine(font, paragraph, maxWidth))
            {
                _wrapped.Add(line);
            }
            _wrapped.Add("");
        }
        if (_wrapped.Count > 0 && _wrapped[^1].Length == 0) _wrapped.RemoveAt(_wrapped.Count - 1);
    }

    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        _portraitArt = _npcKey is not null ? ResolvePortraitArt() : null;
        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadBackdrop(_host.Assets, _backdropPath);
    }

    private Texture2D? ResolvePortraitArt()
    {
        if (_npcKey is null) return null;
        AssetLoader assets = _host.Assets;
        string? occupantPath = OccupantPortraitPath();
        if (occupantPath is not null)
        {
            Texture2D? art = LoadPortraitCached(assets, occupantPath);
            if (art is not null) return art;
        }

        try
        {
            return LoadPortraitCached(assets, PortraitCatalog.NpcPortraitKey(_npcKey));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private string? OccupantPortraitPath()
    {
        if (_npcKey is null) return null;
        const string prefix = "castle_";
        if (!_npcKey.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string role = _npcKey[prefix.Length..];
        if (!PortraitCatalog.OccupantRoles.Contains(role, StringComparer.Ordinal)) return null;
        try
        {
            return PortraitCatalog.CastleOccupantKey(_host.TownState.Meta?.CastleVariant ?? "", role);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static Texture2D? LoadPortraitCached(AssetLoader assets, string path)
    {
        string cacheKey = $"{assets.Root}|{path}";
        if (!_portraitArtCache.TryGetValue(cacheKey, out Texture2D? art))
        {
            art = assets.LoadTexture(path);
            _portraitArtCache[cacheKey] = art;
        }
        return art;
    }

    private int PageCount => _wrapped.Count == 0 ? 1 : (_wrapped.Count + _lineCapacity - 1) / _lineCapacity;

    public void Update(KeyboardState keyboard)
    {
        if (_closed) return;
        _hint.Text = PageCount > 1
            ? Loc.Format("Dialog_HintPage", HintText, _page + 1, PageCount)
            : HintText;

        // The scene is pushed from a location menu by Enter/Space; that key is
        // usually still held on the first Update frame here. Resync the edge
        // bookkeeping with the live keyboard and ignore that frame, otherwise
        // the activating key immediately pages forward (skipping the opening
        // page — or closing a one-page dialogue before it can be read).
        if (!_inputArmed)
        {
            _inputArmed = true;
            _previousKeyboard = keyboard;
            return;
        }

        bool next = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Space)
            || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right);
        bool prev = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left);
        bool esc = UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape);
        _previousKeyboard = keyboard;

        if (esc)
        {
            Close();
            return;
        }

        if (next)
        {
            if (_page + 1 < PageCount) _page++;
            else Close();
        }
        else if (prev && _page > 0)
        {
            _page--;
        }
    }

    private void Close()
    {
        if (_closed) return;
        _closed = true;

        ScriptOutcome? outcome = _selection is not null
            ? ScriptOps.ApplyDialogue(_script, _arc, _world, _inventory, _selection)
            : _poiEvents is { Count: > 0 }
                ? ScriptOps.ApplyEvents(_script, _arc, _world, _inventory, _poiEvents)
                : null;
        if (outcome is { Changed: true })
        {
            _host.TownState.World = outcome.World;
            _host.TownState.Inventory = outcome.Inventory;
            if (_campaignId is not null)
            {
                try
                {
                    _host.Repository.WriteWorld(_campaignId, outcome.World);
                    _host.Repository.WriteInventory(_campaignId, outcome.Inventory);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[dialog] save failed: {ex.Message}");
                }
            }
            _host.Autosave();
        }

        _host.PopScene();
        _onClosed?.Invoke();
    }

    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);
        SpriteFont? font = _host.Font;
        if (font is null) return;

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        UiRenderContext ctx = new(batch, font, _whiteTexture);

        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);
        _header.Day = _host.TownState.Meta?.Day ?? 1;
        _header.Time = _host.TownState.Meta?.Time ?? "morning";
        _header.Gold = _host.TownState.Inventory?.Gold ?? 0;
        _header.AmberShards = _host.TownState.Inventory?.AmberShards ?? 0;
        _header.Draw(ctx);
        // HeaderBar draws its fill only; border it here so its text is not bare.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        DrawPortrait(ctx);
        DrawTranscript(ctx);
        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        batch.End();
    }

    private void DrawPortrait(UiRenderContext ctx)
    {
        Rectangle cardBounds = _portraitBounds;
        cardBounds.Inflate(3, 3);
        TownChrome.DrawCardFill(ctx.Batch, ctx.Pixel, cardBounds);

        if (_portraitArt is not null)
        {
            DrawCovered(ctx, _portraitArt, cardBounds);
            DrawNameplate(ctx);
            TownChrome.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, _portraitBounds, inflate: 3);
            return;
        }

        SpriteFont font = ctx.Font;
        float lineHeight = font.LineSpacing + 2;
        string initial = _speakerName.Length > 0 ? _speakerName[..1] : Loc.Get("Dialog_UnknownInitial");
        bool hasRole = !string.IsNullOrWhiteSpace(_speakerRole);
        float block = font.LineSpacing * InitialScale + InitialGap + lineHeight + (hasRole ? RoleGap + lineHeight : 0f);
        float y = _portraitBounds.Y + Math.Max(0f, (_portraitBounds.Height - block) / 2f);
        float cx = _portraitBounds.X + _portraitBounds.Width / 2f;
        DrawCentered(ctx, initial, cx, y, UiKit.PrimaryTextColor, InitialScale);
        y += font.LineSpacing * InitialScale + InitialGap;
        DrawCentered(ctx, _speakerName, cx, y, UiKit.PrimaryTextColor);
        y += lineHeight;
        if (hasRole)
        {
            y += RoleGap;
            DrawCentered(ctx, _speakerRole!, cx, y, UiKit.DetailTextColor);
        }
        TownChrome.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, _portraitBounds, inflate: 3);
    }

    private void DrawNameplate(UiRenderContext ctx)
    {
        Rectangle b = _portraitBounds;
        SpriteFont font = ctx.Font;
        float lineHeight = font.LineSpacing + 2;
        bool hasRole = !string.IsNullOrWhiteSpace(_speakerRole);
        int rows = 1 + (hasRole ? 1 : 0);
        int stripHeight = 2 * NameplatePadding + (int)Math.Ceiling(rows * lineHeight);
        Rectangle strip = new(b.X, b.Bottom - stripHeight, b.Width, stripHeight);
        ctx.Batch.Draw(ctx.Pixel, strip, new Color(0, 0, 0, NameplateAlpha));
        // Border the nameplate strip itself so the speaker name/role are not
        // bare over the portrait art (NameplatePadding clears the border).
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, strip, UiKit.BorderThickness, UiKit.BorderColor);
        float cx = b.X + b.Width / 2f;
        float y = strip.Y + NameplatePadding;
        DrawCentered(ctx, _speakerName, cx, y, UiKit.PrimaryTextColor);
        y += lineHeight;
        if (hasRole) DrawCentered(ctx, _speakerRole!, cx, y, UiKit.DetailTextColor);
    }

    private void DrawTranscript(UiRenderContext ctx)
    {
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _textBounds, inflate: 3);
        SpriteFont font = ctx.Font;
        float y = _textBounds.Y + UiKit.Padding;
        float lineHeight = font.LineSpacing + 2;
        int start = _page * _lineCapacity;
        int end = Math.Min(_wrapped.Count, start + _lineCapacity);
        for (int i = start; i < end; i++)
        {
            if (y + font.LineSpacing > _textBounds.Bottom + 4) break;
            if (_wrapped[i].Length > 0)
            {
                ctx.Batch.DrawString(font, _wrapped[i],
                    new Vector2(_textBounds.X + UiKit.Padding, y), UiKit.PrimaryTextColor);
            }
            y += lineHeight;
        }
    }

    /// <summary>
    /// Bordered panel behind the hint line, sized to the ellipsized hint
    /// HintStrip draws (left-anchored at its bounds, bottom-anchored at
    /// Bounds.Bottom - LineSpacing). HintStrip itself draws text only.
    /// </summary>
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string text = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        if (text.Length == 0)
        {
            return;
        }

        const int padX = 10;
        const int padY = 2;
        float y = _hint.Bounds.Bottom - ctx.Font.LineSpacing;
        int panelX = _hint.Bounds.X - padX;
        int panelWidth = (int)Math.Ceiling(ctx.Font.MeasureString(text).X) + 2 * padX;
        if (panelWidth > VirtualScreen.Width - panelX)
        {
            panelWidth = VirtualScreen.Width - panelX;
        }

        int panelHeight = ctx.Font.LineSpacing + 2 * padY;
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(panelX, (int)Math.Round(y) - padY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
    }

    private static void DrawCovered(UiRenderContext ctx, Texture2D texture, Rectangle destination)
    {
        float scaleX = (float)destination.Width / texture.Width;
        float scaleY = (float)destination.Height / texture.Height;
        float scale = Math.Max(scaleX, scaleY);
        int sourceWidth = Math.Min(texture.Width, (int)Math.Ceiling(destination.Width / scale));
        int sourceHeight = Math.Min(texture.Height, (int)Math.Ceiling(destination.Height / scale));
        int sourceX = Math.Max(0, (texture.Width - sourceWidth) / 2);
        int sourceY = Math.Max(0, (texture.Height - sourceHeight) / 2);
        ctx.Batch.Draw(texture, destination, new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight), Color.White);
    }

    private static void DrawCentered(UiRenderContext ctx, string text, float centerX, float y, Color color, float scale = 1f)
    {
        if (text.Length == 0) return;
        float width = ctx.Font.MeasureString(text).X * scale;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(centerX - width / 2f, y), color,
            0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private static IReadOnlyList<string> WrapLine(SpriteFont font, string text, float maxWidth)
    {
        var wrapped = new List<string>();
        string current = string.Empty;
        foreach (string word in text.Split(' ', '\n', '\r', '\t'))
        {
            if (word.Length == 0) continue;
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length == 0 || font.MeasureString(candidate).X <= maxWidth)
            {
                current = candidate;
            }
            else
            {
                wrapped.Add(current);
                current = word;
            }
        }
        if (current.Length > 0) wrapped.Add(current);
        return wrapped;
    }

    private static NpcProfile? FindProfile(IReadOnlyList<NpcProfile>? roster, string npcId)
    {
        foreach (NpcProfile candidate in roster ?? [])
        {
            string key = string.IsNullOrWhiteSpace(candidate.Id) ? candidate.Name : candidate.Id;
            if (string.Equals(key, npcId, StringComparison.Ordinal)) return candidate;
        }
        return null;
    }
}
