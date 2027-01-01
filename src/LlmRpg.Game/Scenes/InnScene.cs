using LlmRpg.Core.Themes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Town;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Sunlit Inn: flat Rest / Eat service menu, two DialogScene talk rows
// (Innkeeper / Inn patron), and Leave. Rest advances to the next morning
// and restores the roster; Eat is a gold-cost restore. Successful ops
// replace TownState records and Autosave(). ASCII "=>" stands in for the
// arrow glyph, which the Dialogue font does not carry. Born-mid-flow gate
// + resume resync prevent a held Enter/Esc phantom-activating a row.

/// <summary>Sunlit Inn: Rest/Eat services, two talk rows, and Leave.</summary>
public sealed class InnScene : ITownScene
{

    private const int Margin = 16;
    private const int HeaderHeight = 36;
    private const int HeaderGap = 8;
    private const int TitleGap = 4;
    private const int FlavorGap = 12;
    private const int ToastRows = 2;
    private const int ToastGap = 8;

    // Fallback line height when the host font failed to load (Draw then clears only).
    private const int EstimatedLineHeight = 22;

    private static string TitleText => ThemePackRegistry.Current.Town.Location("inn").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("inn").Flavor;
    private static string InnkeeperRowText => Loc.Get("Inn_InnkeeperRow");
    private static string InnPatronRowText => Loc.Get("Inn_InnPatronRow");
    private static string LeaveRowText => Loc.Get("Inn_LeaveRow");
    private static string HintText => Loc.Get("Inn_Hint");
    private static string RestToastText => Loc.Get("Inn_RestToast");
    private static string EatToastText => Loc.Get("Inn_EatToast");

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;

    private CampaignMeta _meta;
    private PartyFile _party;
    private InventoryFile _inventory;

    private readonly int _band;
    private readonly int _titleY;
    private readonly int _flavorY;

    private readonly HeaderBar _header;
    private readonly MenuList _list;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    // Born-mid-flow gate: the pushing Enter may still be held on frame 1.
    private bool _acceptActivations;

    private KeyboardState _previousKeyboard = new();

    // Raised on talk pushes: the dialog's Esc may still be held on the pop frame.
    private bool _resumeResync;

    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>Always false: Leave and Esc both pop to town; the scene never exits the game.</summary>
    public bool ExitRequested => false;

    /// <summary>Requires a loaded TownState (Meta + Party + Inventory); a null is a host bug, not player input.</summary>
    public InnScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        _meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes InnScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes InnScene (a host bug, not player input).");
        _inventory = host.TownState.Inventory
            ?? throw new InvalidOperationException(
                "TownState.Inventory is null — the host must load a campaign before town pushes InnScene (a host bug, not player input).");

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin + HeaderHeight + HeaderGap;
        _flavorY = _titleY + _band + TitleGap;
        int listY = _flavorY + _band + FlavorGap;

        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);

        _header = new HeaderBar(
            new Rectangle(Margin, Margin, VirtualScreen.Width - 2 * Margin, HeaderHeight),
            _meta.Day, _meta.Time, _inventory.Gold, _inventory.AmberShards);

        _list = new MenuList(new Rectangle(Margin, listY, VirtualScreen.Width - 2 * Margin, listHeight), []);
        _list.Activated += OnListActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            HintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildRows();
    }

    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "inn");
    }

    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        RefreshHeader();

        _list.Update(keyboard);

        _acceptActivations = true;

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene();
        }

        _previousKeyboard = keyboard;
    }

    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return;
        }

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);
        UiRenderContext ctx = new(batch, font, _whiteTexture);
        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        _header.Draw(ctx);
        // HeaderBar draws its fill only; border it here so its text is not bare.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, _header.Bounds, UiKit.BorderThickness, UiKit.BorderColor);

        DrawTitleFlavorPanel(ctx);
        DrawCentered(ctx, TitleText, _titleY, UiKit.PrimaryTextColor);
        DrawCentered(ctx, FlavorText, _flavorY, UiKit.DetailTextColor);

        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _list.Bounds);
        _list.Draw(ctx);
        DrawHintPanel(ctx);
        _hint.Draw(ctx);
        if (_toasts.Count > 0)
        {
            // ToastStack draws text only; back it with a bordered panel.
            TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _toasts.Bounds, inflate: 0);
        }

        _toasts.Draw(ctx);
        batch.End();
    }

    private void RefreshHeader()
    {
        _header.Day = _meta.Day;
        _header.Time = _meta.Time;
        _header.Gold = _inventory.Gold;
        _header.AmberShards = _inventory.AmberShards;
    }

    private void RebuildRows()
    {
        int day = _meta.Day;

        _list.Rows =
        [
            new MenuRow(Loc.Format("Inn_RestRow", day, day + 1)),
            new MenuRow(Loc.Format("Inn_EatRow", TownServices.EatGoldCost)),
            new MenuRow(InnkeeperRowText),
            new MenuRow(InnPatronRowText),
            new MenuRow(LeaveRowText),
        ];
    }

    private void OnListActivated(int index)
    {
        if (!_acceptActivations)
        {
            return;
        }

        switch (index)
        {
            case 0:
                Rest();
                break;

            case 1:
                Eat();
                break;

            case 2:
                PushTalk("innkeeper");
                break;

            case 3:
                PushTalk("inn_patron");
                break;

            case 4:
                _host.PopScene();
                break;
        }
    }

    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("inn")));
        _resumeResync = true;
    }

    private void Rest()
    {
        CampaignMeta meta = _meta;
        PartyFile party = _party;

        Commit(RestToastText, () =>
        {
            (CampaignMeta restedMeta, PartyFile restedParty) = TownServices.Rest(meta, party);

            _meta = restedMeta;
            _party = restedParty;

            TownState state = _host.TownState;
            state.Meta = restedMeta;
            state.Party = restedParty;
        });
    }

    private void Eat()
    {
        PartyFile party = _party;
        InventoryFile inv = _inventory;

        Commit(EatToastText, () =>
        {
            (PartyFile fed, InventoryFile paid) = TownServices.Eat(party, inv);

            _party = fed;
            _inventory = paid;

            TownState state = _host.TownState;
            state.Party = fed;
            state.Inventory = paid;
        });
    }

    // Pure op first: only on success Autosave() (explicit action, never per frame) and rebuild rows.
    private void Commit(string successMessage, Action op)
    {
        try
        {
            op();
            _host.Autosave();
            RebuildRows();
            _toasts.Add(successMessage);
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
        }
    }

    // One bordered panel behind the title + flavor block (text positions
    // unchanged; the panel is fitted to the widest line, centered).
    private void DrawTitleFlavorPanel(UiRenderContext ctx)
    {
        if (TitleText.Length == 0 && FlavorText.Length == 0)
        {
            return;
        }

        float textWidth = Math.Max(
            ctx.Font.MeasureString(TitleText).X,
            ctx.Font.MeasureString(FlavorText).X);
        int width = (int)Math.Ceiling(textWidth) + 2 * UiKit.Padding;
        int maxWidth = VirtualScreen.Width - 2 * Margin;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int x = Margin + Math.Max(0, (maxWidth - width) / 2);
        int y = _titleY - UiKit.Padding;
        int height = (_flavorY - _titleY + _band) + 2 * UiKit.Padding;
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(x, y, width, height), inflate: 0);
    }

    // Bordered panel hugging the hint line (HintStrip draws text only, at
    // Bounds.Bottom - LineSpacing from Bounds.X; the panel preserves that).
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string displayed = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(displayed).X) + 2 * UiKit.Padding;
        if (width > _hint.Bounds.Width)
        {
            width = _hint.Bounds.Width;
        }

        int y = _hint.Bounds.Bottom - ctx.Font.LineSpacing - UiKit.Padding;
        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 2 * UiKit.Padding;
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(_hint.Bounds.X, y, width, height), inflate: 0);
    }

    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }
}
