using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Shared equip screen (town Status/Town X and DiveScene X; not reachable
// from combat). Member tabs (active party only) + step A slot list, step B
// compatible items; commits go through EquipOps, then Autosave() and a
// return to step A. Ctor reads no files; Autosave is per-commit only.

/// <summary>Shared equip screen: member tabs, slot list, then compatible-item list.</summary>
public sealed class EquipScene : ITownScene
{

    private const int Margin = 16;
    private const int TitleGap = 8;
    private const int TabGap = 8;
    private const int PanelGap = 8;
    private const int ToastGap = 8;
    private const int ToastRows = 2;
    private const int TabSpacing = 24;
    private const int TabPadX = 6;

    private const int TabY = 52;
    private const int HeaderY = 88;
    private const int HeaderHeight = 34;
    private const int ContentTop = 128;
    private const int ContentBottom = 542;
    private const int PortraitX = 24;
    private const int PortraitWidth = 300;
    private const int ListX = 340;
    private const int ListWidth = 660;
    private const int PanelGapY = 8;
    private const int RowHeightPad = 4;

    private const int FrameCornerOuter = 44;
    private const int FrameCornerPanel = 24;
    private const int FrameCornerPortrait = 32;
    private const int FrameCornerPlaque = 14;

    private const float TitleScale = 0.86f;
    private const float HeaderScale = 0.84f;
    private const float RowScale = 0.78f;
    private const float HintScale = 0.60f;

    private static string TitleText => Loc.Get("Equip_Title");
    private static string SlotHintText => Loc.Get("Equip_HintSlot");
    private static string ItemHintText => Loc.Get("Equip_HintItem");
    private static string EmptyItemsText => Loc.Get("Equip_EmptyItems");

    // Fallback line height when the host font failed to load (Draw then clears only).
    private const int EstimatedLineHeight = 22;

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private static readonly Rectangle OuterBounds = new(8, 8, VirtualScreen.Width - 16, VirtualScreen.Height - 26);
    private static readonly Rectangle TitlePlaqueBounds = new((VirtualScreen.Width - 300) / 2, 12, 300, 36);
    private static readonly Rectangle HeaderStripBounds = new(24, HeaderY, 976, HeaderHeight);
    private static readonly Rectangle PortraitCardBounds = new(PortraitX, ContentTop, PortraitWidth, ContentBottom - ContentTop);

    private enum EquipStep
    {
        Slots,
        Items,
    }

    private sealed record EquipChoice(bool IsUnequip, string ItemId);

    private readonly TownGame _host;

    private readonly int _band;
    private readonly int _titleY;
    private readonly int _tabY;
    private readonly int _headerY;

    private readonly Rectangle _listPanelBounds;
    private readonly Rectangle _listContentBounds;
    private readonly MenuList _list;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    private string _panelTitle = Loc.Get("Equip_PanelSlots");
    private string _hintText = SlotHintText;
    private int _listScrollOffset;

    private Texture2D _whiteTexture = null!;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private Texture2D?[] _memberArt = [];

    private static readonly Dictionary<string, Texture2D?> _characterArtCache = [];

    private int _selectedMember;

    private EquipStep _step = EquipStep.Slots;
    private int _selectedSlot;

    private List<EquipChoice> _choices = [];

    private KeyboardState _previousKeyboard = new();
    private bool _acceptActivations;

    // Born-mid-flow resync: the pushing key may still be held on frame 1.
    private bool _resumeResync = true;

    /// <summary>Always false: Esc walks step B to step A to pop, never exits the game.</summary>
    public bool ExitRequested => false;

    /// <summary>Requires a loaded TownState (Party + Inventory); a null is a host bug, not player input.</summary>
    public EquipScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.TownState.Party is null || host.TownState.Inventory is null)
        {
            throw new InvalidOperationException(
                "TownState is not fully loaded (Party/Inventory null) — the host must load a campaign before pushing EquipScene (a host bug, not player input).");
        }

        _host = host;

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        _titleY = Margin;
        _tabY = _titleY + _band + TitleGap;
        _headerY = _tabY + _band + TabGap;

        _listPanelBounds = new Rectangle(ListX, ContentTop, ListWidth, ContentBottom - ContentTop);
        _listContentBounds = new Rectangle(
            _listPanelBounds.X + 26,
            _listPanelBounds.Y + 46,
            _listPanelBounds.Width - 52,
            _listPanelBounds.Height - 64);

        _list = new MenuList(_listContentBounds, []);
        _list.VisibleRows = Math.Max(1, _listContentBounds.Height / Math.Max(1, _band));
        _list.Activated += OnListActivated;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            SlotHintText);

        _toasts = new ToastStack(
            new Rectangle(_listContentBounds.X, _listContentBounds.Bottom - ToastRows * _band, _listContentBounds.Width, ToastRows * _band),
            ToastRows);

        RebuildRows();
    }

    /// <summary>Creates the white texture and preloads active members' portraits.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        _cardArt = HeroCardArt.Load(_host.Assets);

        IReadOnlyList<Character> members = ActiveMembers();
        _memberArt = new Texture2D?[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            _memberArt[i] = ResolveMemberPortrait(members[i]);
        }
    }

    /// <summary>Feeds the list; Left/Right wraps member tabs (resetting to step A); Esc walks back.</summary>
    public void Update(KeyboardState keyboard)
    {
        if (_resumeResync)
        {
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        _list.Update(keyboard);
        _acceptActivations = true;

        int memberCount = ActiveCount();
        bool tabMoved = false;
        if (memberCount > 0)
        {
            if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
            {
                _selectedMember = (_selectedMember - 1 + memberCount) % memberCount;
                tabMoved = true;
            }
            else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
            {
                _selectedMember = (_selectedMember + 1) % memberCount;
                tabMoved = true;
            }
        }

        if (tabMoved)
        {
            _selectedSlot = 0;
            _step = EquipStep.Slots;
            RebuildRows();
            _list.Select(0);
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            if (_step == EquipStep.Items)
            {
                _step = EquipStep.Slots;
                RebuildRows();
                _list.Select(_selectedSlot);
            }
            else
            {
                _host.PopScene();
            }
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
        TownChrome.DrawBackdrop(batch, _whiteTexture, null);

        DrawOuterFrame(ctx);
        DrawTitlePlaque(ctx);

        IReadOnlyList<Character> members = ActiveMembers();
        if (members.Count > 0)
        {
            _selectedMember = Math.Clamp(_selectedMember, 0, members.Count - 1);
            Character member = members[_selectedMember];

            DrawTabs(ctx, members);
            DrawHeader(ctx, member);
            DrawPortraitCard(ctx, member);
            DrawPanelFrame(ctx, member);
            DrawListRows(ctx);
        }
        else
        {
            DrawPanelFrame(ctx, null);
            ctx.Batch.DrawString(
                font, Loc.Get("Equip_NoActiveMembers"),
                new Vector2(_listContentBounds.X, _listContentBounds.Y),
                GothicUi.MutedText);
        }

        // DrawKeyHint / ToastStack draw text only; back each with a bordered
        // panel before drawing the text (the toast panel only when there is
        // a toast to show). The toast bounds sit inside the list panel, but
        // the nested panel keeps the toast text explicitly bordered.
        DrawHintPanel(ctx);
        GothicUi.DrawKeyHint(
            batch, font, _hintText,
            new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height),
            VirtualScreen.Height - 22, HintScale);
        DrawToastPanel(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    private void RebuildRows()
    {
        _choices = [];
        _listScrollOffset = 0;

        PartyFile? party = _host.TownState.Party;
        InventoryFile? inventory = _host.TownState.Inventory;
        if (party is null || inventory is null || party.Active.Count == 0)
        {
            _list.Rows = [new MenuRow(Loc.Get("Equip_NoActiveMembers"), Dim: true)];
            _panelTitle = "";
            _hintText = SlotHintText;
            return;
        }

        _selectedMember = Math.Clamp(_selectedMember, 0, party.Active.Count - 1);
        Character member = party.Active[_selectedMember];

        if (_step == EquipStep.Slots)
        {
            _panelTitle = Loc.Get("Equip_PanelSlots");
            _hintText = SlotHintText;

            var rows = new List<MenuRow>(EquipOps.Slots.Count);
            foreach (string slot in EquipOps.Slots)
            {
                rows.Add(new MenuRow(Loc.Format("Equip_SlotRow", slot.ToUpperInvariant(), DescribeSlotItem(member, slot))));
            }

            _list.Rows = rows;
            _list.Select(_selectedSlot);
            return;
        }

        string slotName = EquipOps.Slots[Math.Clamp(_selectedSlot, 0, EquipOps.Slots.Count - 1)];
        _panelTitle = Loc.Format("Equip_PanelChooseItem", slotName.ToUpperInvariant());
        _hintText = ItemHintText;

        var itemRows = new List<MenuRow>();
        var choices = new List<EquipChoice>();

        string? equippedId = CurrentSlot(member.Equipment, slotName);
        if (equippedId is not null)
        {
            choices.Add(new EquipChoice(IsUnequip: true, equippedId));
            itemRows.Add(new MenuRow(Loc.Format("Equip_UnequipRow", ItemName(equippedId))));
        }

        foreach (InventoryItem stack in inventory.Items)
        {
            if (stack.Qty < 1)
            {
                continue;
            }

            ItemDef? item = TryResolveItem(stack.ItemId);
            if (item is null || item.Type != slotName || !item.AllowsClass(member.ClassId))
            {
                continue;
            }

            choices.Add(new EquipChoice(IsUnequip: false, item.Id));
            itemRows.Add(new MenuRow(ItemRowText(item, stack.Qty)));
        }

        if (itemRows.Count == 0)
        {
            _list.Rows = [new MenuRow(EmptyItemsText, Dim: true)];
            return;
        }

        _choices = choices;
        _list.Rows = itemRows;
        _list.Select(0);
    }

    private void OnListActivated(int index)
    {
        if (!_acceptActivations)
        {
            return;
        }

        if (_step == EquipStep.Slots)
        {
            if (index < 0 || index >= EquipOps.Slots.Count)
            {
                return;
            }

            _selectedSlot = index;
            _step = EquipStep.Items;
            RebuildRows();
            _list.Select(0);
            return;
        }

        if (index < 0 || index >= _choices.Count)
        {
            return;
        }

        CommitChoice(_choices[index]);
    }

    // Pure op first: only on success replace Party/Inventory, then Autosave() (explicit action, never per frame).
    private void CommitChoice(EquipChoice choice)
    {
        TownState state = _host.TownState;
        PartyFile? party = state.Party;
        InventoryFile? inventory = state.Inventory;
        if (party is null || inventory is null || _selectedMember >= party.Active.Count)
        {
            return;
        }

        Character member = party.Active[_selectedMember];
        string slotName = EquipOps.Slots[Math.Clamp(_selectedSlot, 0, EquipOps.Slots.Count - 1)];

        try
        {
            PartyFile nextParty;
            InventoryFile nextInventory;
            string message;

            if (choice.IsUnequip)
            {
                (nextParty, nextInventory) =
                    EquipOps.Unequip(party, inventory, member.Id, slotName);
                message = Loc.Format("Equip_ToastUnequipped", ItemName(choice.ItemId), member.Name);
            }
            else
            {
                (nextParty, nextInventory) =
                    EquipOps.Equip(party, inventory, member.Id, choice.ItemId);
                message = Loc.Format("Equip_ToastEquipped", ItemName(choice.ItemId), member.Name);
            }

            state.Party = nextParty;
            state.Inventory = nextInventory;
            _host.Autosave();
            _toasts.Add(message);
            _step = EquipStep.Slots;
            RebuildRows();
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
        }
        catch (ArgumentException ex)
        {
            _toasts.Add(ex.Message);
        }
    }

    private void DrawOuterFrame(UiRenderContext ctx)
    {
        ctx.Batch.Draw(ctx.Pixel, OuterBounds, new Color(8, 10, 14) * 0.92f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, OuterBounds, FrameCornerOuter);
    }

    private void DrawTitlePlaque(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        Rectangle plaque = TitlePlaqueBounds;
        ctx.Batch.Draw(ctx.Pixel, plaque, new Color(10, 13, 19) * 0.96f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, plaque, FrameCornerPlaque);

        float w = font.MeasureString(TitleText).X * TitleScale;
        float h = font.LineSpacing * TitleScale;
        Vector2 pos = new(plaque.X + ((plaque.Width - w) / 2f), plaque.Y + ((plaque.Height - h) / 2f));
        ctx.Batch.DrawString(font, TitleText, pos + new Vector2(1, 1), Color.Black * 0.75f, 0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(font, TitleText, pos, GothicUi.GoldBright, 0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
    }

    // Bordered panel behind the footer key-hint line. DrawKeyHint draws
    // shadowed text only (centered at VirtualScreen.Height - 22, HintScale);
    // this panel is fitted to that measured text with padding, preserving
    // its position. Drawn before the hint so the text sits on top.
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (string.IsNullOrEmpty(_hintText))
        {
            return;
        }

        const int hintY = VirtualScreen.Height - 22;
        const int padX = 10;
        const int padY = 2;
        float textWidth = ctx.Font.MeasureString(_hintText).X * HintScale;
        int panelWidth = (int)Math.Ceiling(textWidth) + 2 * padX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
        }

        int panelHeight = (int)Math.Ceiling(ctx.Font.LineSpacing * HintScale) + 2 * padY;
        int panelX = Math.Clamp((int)Math.Floor((VirtualScreen.Width - textWidth) / 2f) - padX, 0, VirtualScreen.Width - panelWidth);
        int panelY = Math.Clamp(hintY - padY, 0, Math.Max(0, VirtualScreen.Height - panelHeight));
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(panelX, panelY, panelWidth, panelHeight), inflate: 0);
    }

    // Bordered panel behind the toast stack (ToastStack draws text only,
    // with its own Padding inset). Only drawn when there is a toast.
    private void DrawToastPanel(UiRenderContext ctx)
    {
        if (_toasts.Count == 0)
        {
            return;
        }

        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _toasts.Bounds, inflate: 0);
    }

    private void DrawTabs(UiRenderContext ctx, IReadOnlyList<Character> members)
    {
        SpriteFont font = ctx.Font;
        int count = members.Count;
        if (count == 0)
        {
            return;
        }

        const float maxGap = 26f;
        const float minGap = 16f;
        float sum = 0f;
        for (int i = 0; i < count; i++)
        {
            sum += font.MeasureString(members[i].Name).X;
        }

        float maxWidth = VirtualScreen.Width - 140f;
        float scale = 0.82f;
        float gap = maxGap;
        if ((sum * scale) + (gap * (count - 1)) > maxWidth)
        {
            gap = minGap;
            float availableForNames = maxWidth - (gap * (count - 1));
            if (sum > 0f && availableForNames > 0f)
            {
                scale = Math.Min(scale, availableForNames / sum);
            }
        }

        float total = (sum * scale) + (gap * (count - 1));
        float x = (VirtualScreen.Width - total) / 2f;

        // One bordered panel behind the whole tab row (names + separators
        // + selected underline). Text positions are unchanged; the panel is
        // fitted to the measured row with padding so the border clears the
        // text and the underline.
        {
            const int padX = 12;
            const int padY = 6;
            int panelWidth = (int)Math.Ceiling(total) + 2 * padX;
            if (panelWidth > VirtualScreen.Width)
            {
                panelWidth = VirtualScreen.Width;
            }

            int panelHeight = (int)Math.Ceiling(font.LineSpacing * scale) + 2 * padY;
            int panelX = Math.Clamp((int)Math.Floor(x - padX), 0, VirtualScreen.Width - panelWidth);
            TownChrome.DrawCardPanel(
                ctx.Batch, ctx.Pixel, _cardArt,
                new Rectangle(panelX, _tabY - padY, panelWidth, panelHeight), inflate: 0);
        }

        for (int i = 0; i < count; i++)
        {
            string name = members[i].Name;
            float width = font.MeasureString(name).X * scale;
            if (i > 0)
            {
                const string sep = "|";
                float sepW = font.MeasureString(sep).X * scale;
                ctx.Batch.DrawString(
                    font, sep, new Vector2(x - (gap / 2f) - (sepW / 2f), _tabY),
                    GothicUi.GoldMid * 0.45f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }

            bool selected = i == _selectedMember;
            Color color = selected ? GothicUi.GoldBright : GothicUi.MutedText;
            if (selected)
            {
                ctx.Batch.DrawString(font, name, new Vector2(x + 1, _tabY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                float underlineW = width + 12f;
                ctx.Batch.Draw(
                    ctx.Pixel,
                    new Rectangle((int)(x - 6f), (int)(_tabY + (font.LineSpacing * scale) + 2f), (int)underlineW, 2),
                    GothicUi.GoldBright);
            }

            ctx.Batch.DrawString(font, name, new Vector2(x, _tabY), color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            x += width + gap;
        }
    }

    private void DrawHeader(UiRenderContext ctx, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle strip = HeaderStripBounds;
        ctx.Batch.Draw(ctx.Pixel, strip, new Color(10, 13, 19) * 0.86f);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(strip.X, strip.Y, strip.Width, 1), GothicUi.GoldMid * 0.55f);
        ctx.Batch.Draw(ctx.Pixel, new Rectangle(strip.X, strip.Bottom - 1, strip.Width, 1), GothicUi.GoldMid * 0.55f);
        // Full border (not just top/bottom rules) so the header line and
        // HP/TP pools sit inside a bordered strip.
        GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, strip, UiKit.BorderThickness, UiKit.BorderColor);

        ClassDef? resolvedClass = TryResolveClass(member.ClassId);
        string className = resolvedClass is not null ? resolvedClass.Name : member.ClassId;
        string left = Loc.Format("Equip_HeaderLeft", member.Level, className.ToUpperInvariant(), member.Name.ToUpperInvariant());
        ctx.Batch.DrawString(font, left, new Vector2(strip.X + 14f + 1f, strip.Y + 6f + 1f), Color.Black * 0.75f, 0f, Vector2.Zero, HeaderScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(font, left, new Vector2(strip.X + 14f, strip.Y + 6f), GothicUi.GoldBright, 0f, Vector2.Zero, HeaderScale, SpriteEffects.None, 0f);

        DerivedStats? derived = TryDerive(member);
        string pools = derived is not null
            ? Loc.Format("Equip_HeaderPools", member.Hp, derived.MaxHp, member.Tp, derived.MaxTp)
            : Loc.Format("Equip_HeaderPoolsUnknown", member.Hp, member.Tp);
        float poolsW = font.MeasureString(pools).X * 0.70f;
        ctx.Batch.DrawString(
            font, pools,
            new Vector2(strip.Right - 14f - poolsW, strip.Y + 7f),
            UiKit.PrimaryTextColor, 0f, Vector2.Zero, 0.70f, SpriteEffects.None, 0f);
    }

    private void DrawPortraitCard(UiRenderContext ctx, Character member)
    {
        SpriteFont font = ctx.Font;
        Rectangle card = PortraitCardBounds;

        Texture2D? backdrop = _cardArt.BackdropFor(member.ClassId);
        if (backdrop is not null)
        {
            DrawCovered(ctx, backdrop, card);
            ctx.Batch.Draw(ctx.Pixel, card, new Color(8, 10, 14) * 0.32f);
        }
        else
        {
            Color accent = HeroCardArt.FallbackBackdropColor(member.ClassId);
            Color top = Color.Lerp(new Color(32, 30, 38), accent, 0.35f);
            GothicUi.DrawVerticalGradient(ctx.Batch, ctx.Pixel, card, top, new Color(12, 12, 16));
        }

        Texture2D? art = _selectedMember >= 0 && _selectedMember < _memberArt.Length
            ? _memberArt[_selectedMember]
            : null;
        if (art is not null)
        {
            DrawCovered(ctx, art, new Rectangle(card.X + 3, card.Y + 3, card.Width - 6, card.Height - 6), verticalAnchor: 0f);
        }

        GothicUi.DrawVerticalGradient(
            ctx.Batch, ctx.Pixel, new Rectangle(card.X + 1, card.Y + 1, card.Width - 2, 128),
            new Color(6, 8, 12) * 0.72f, new Color(6, 8, 12) * 0f);
        GothicUi.DrawVerticalGradient(
            ctx.Batch, ctx.Pixel, new Rectangle(card.X + 1, card.Bottom - 160, card.Width - 2, 159),
            new Color(6, 8, 12) * 0f, new Color(6, 8, 12) * 0.94f);

        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, card, FrameCornerPortrait);

        float left = card.X + 18f;
        DrawScaledText(ctx.Batch, font, Loc.Get("Equip_LevelLabel"), new Vector2(left, card.Y + 14f), GothicUi.GoldMid, 0.62f, shadow: true);
        DrawScaledText(ctx.Batch, font, member.Level.ToString(), new Vector2(left, card.Y + 31f), GothicUi.GoldBright, 1.55f, shadow: true);

        float right = card.Right - 18f;
        ClassDef? resolvedClass = TryResolveClass(member.ClassId);
        string className = resolvedClass is not null ? resolvedClass.Name : member.ClassId;
        DrawRightAligned(ctx.Batch, font, className.ToUpperInvariant(), right, card.Y + 14f, GothicUi.GoldBright, 0.78f, shadow: true);
        string race = string.IsNullOrWhiteSpace(member.Gender) || member.Gender == "unspecified"
            ? member.Race.ToUpperInvariant()
            : Loc.Format("Equip_RaceGender", member.Race.ToUpperInvariant(), member.Gender.ToUpperInvariant());
        DrawRightAligned(ctx.Batch, font, race, right, card.Y + 38f, UiKit.RowTextColor, 0.68f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            Loc.Format("Equip_DutyFaith", member.Duty.ToUpperInvariant(), member.Faith.ToUpperInvariant()),
            right, card.Y + 58f, GothicUi.MutedText, 0.64f, shadow: true);

        DerivedStats? derived = TryDerive(member);
        int maxHp = derived?.MaxHp ?? 0;
        int maxTp = derived?.MaxTp ?? 0;
        float meterX = card.X + 18f;
        float meterW = card.Width - 36f;
        float hpLabelY = card.Bottom - 124f;

        DrawScaledText(ctx.Batch, font, Loc.Get("Equip_StatHp"), new Vector2(meterX, hpLabelY), GothicUi.LogHeal, 0.70f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            maxHp > 0
                ? Loc.Format("Equip_MeterValue", Math.Max(0, member.Hp), maxHp)
                : Loc.Format("Equip_MeterValueUnknown", Math.Max(0, member.Hp)),
            meterX + meterW, hpLabelY, UiKit.PrimaryTextColor, 0.70f, shadow: true);
        float hpRatio = maxHp > 0 ? Math.Clamp(member.Hp / (float)maxHp, 0f, 1f) : 0f;
        GothicUi.DrawMeter(
            ctx.Batch, ctx.Pixel,
            new Rectangle((int)meterX, (int)(hpLabelY + 18f), (int)meterW, 10),
            hpRatio, -1f, GothicUi.HpStart, GothicUi.HpEnd);

        float tpLabelY = hpLabelY + 42f;
        DrawScaledText(ctx.Batch, font, Loc.Get("Equip_StatTp"), new Vector2(meterX, tpLabelY), GothicUi.TpEnd, 0.70f, shadow: true);
        DrawRightAligned(
            ctx.Batch, font,
            maxTp > 0
                ? Loc.Format("Equip_MeterValue", Math.Max(0, member.Tp), maxTp)
                : Loc.Format("Equip_MeterValueUnknown", Math.Max(0, member.Tp)),
            meterX + meterW, tpLabelY, UiKit.PrimaryTextColor, 0.70f, shadow: true);
        float tpRatio = maxTp > 0 ? Math.Clamp(member.Tp / (float)maxTp, 0f, 1f) : 0f;
        GothicUi.DrawMeter(
            ctx.Batch, ctx.Pixel,
            new Rectangle((int)meterX, (int)(tpLabelY + 18f), (int)meterW, 10),
            tpRatio, -1f, GothicUi.TpStart, GothicUi.TpEnd);

        string status = member.Hp <= 0 ? Loc.Get("Equip_StatusFallen") : Loc.Get("Equip_StatusNormal");
        DrawScaledText(
            ctx.Batch, font, Loc.Format("Equip_StatusLine", status),
            new Vector2(meterX, card.Bottom - 36f),
            member.Hp <= 0 ? GothicUi.HitRing : GothicUi.MutedText, 0.68f, shadow: true);
    }

    private void DrawPanelFrame(UiRenderContext ctx, Character? member)
    {
        SpriteFont font = ctx.Font;
        Rectangle bounds = _listPanelBounds;

        Texture2D? classBackdrop = member is not null ? _cardArt.BackdropFor(member.ClassId) : null;
        if (classBackdrop is not null)
        {
            DrawCovered(ctx, classBackdrop, bounds);
            ctx.Batch.Draw(ctx.Pixel, bounds, new Color(8, 10, 14) * 0.86f);
        }
        else
        {
            Color top = new(32, 29, 30);
            GothicUi.DrawVerticalGradient(ctx.Batch, ctx.Pixel, bounds, top, new Color(16, 15, 18));
        }

        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, bounds, FrameCornerPanel);

        string title = _panelTitle;
        if (title.Length > 0)
        {
            float tw = font.MeasureString(title).X * 0.74f;
            float titleX = bounds.X + ((bounds.Width - tw) / 2f);
            float titleY = bounds.Y + 9f;
            ctx.Batch.DrawString(font, title, new Vector2(titleX + 1, titleY + 1), Color.Black * 0.75f, 0f, Vector2.Zero, 0.74f, SpriteEffects.None, 0f);
            ctx.Batch.DrawString(font, title, new Vector2(titleX, titleY), GothicUi.GoldBright, 0f, Vector2.Zero, 0.74f, SpriteEffects.None, 0f);

            float lineY = titleY + (font.LineSpacing * 0.74f / 2f);
            Color lineColor = GothicUi.GoldMid * 0.42f;
            int leftEnd = Math.Max(bounds.X + 12, (int)titleX - 8);
            if (leftEnd > bounds.X + 22)
            {
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X + 22, (int)lineY, leftEnd - (bounds.X + 22), 1), lineColor);
            }

            int rightStart = (int)(titleX + tw) + 8;
            int rightEnd = bounds.Right - 22;
            if (rightEnd > rightStart)
            {
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(rightStart, (int)lineY, rightEnd - rightStart, 1), lineColor);
            }
        }
    }

    private void DrawListRows(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        IReadOnlyList<MenuRow> rows = _list.Rows;
        if (rows.Count == 0)
        {
            return;
        }

        Rectangle bounds = _listContentBounds;
        float rowHeight = (font.LineSpacing * RowScale) + 8f;
        int visible = Math.Max(1, (int)(bounds.Height / rowHeight));
        int selected = _list.SelectedIndex;

        int offset = _listScrollOffset;
        if (offset > Math.Max(0, rows.Count - visible))
        {
            offset = Math.Max(0, rows.Count - visible);
        }

        if (selected >= 0)
        {
            if (selected < offset)
            {
                offset = selected;
            }
            else if (selected >= offset + visible)
            {
                offset = selected - visible + 1;
            }
        }

        _listScrollOffset = offset;

        for (int i = offset; i < rows.Count && i < offset + visible; i++)
        {
            MenuRow row = rows[i];
            bool isSelected = i == selected;
            float y = bounds.Y + (i - offset) * rowHeight;

            if (isSelected)
            {
                Rectangle band = new(bounds.X - 8, (int)y - 2, bounds.Width + 16, (int)rowHeight - 2);
                ctx.Batch.Draw(ctx.Pixel, band, GothicUi.ChipFill * 0.92f);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(band.X, band.Y, band.Width, 1), GothicUi.GoldBright);
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(band.X, band.Bottom - 1, band.Width, 1), GothicUi.GoldBright * 0.65f);
            }

            Color labelColor = isSelected
                ? GothicUi.GoldBright
                : row.Dim ? GothicUi.MutedText * 0.7f : GothicUi.Ivory;
            Color detailColor = isSelected
                ? GothicUi.GoldBright
                : row.Dim ? GothicUi.MutedText * 0.7f : GothicUi.MutedText;

            const float scale = RowScale;
            float innerWidth = bounds.Width - 16f;
            string? detail = row.Detail is string d && d.Length > 0 ? d : null;
            float detailWidth = 0f;
            if (detail is not null)
            {
                detail = GothicUi.FitText(font, detail, innerWidth, scale);
                detailWidth = font.MeasureString(detail).X * scale;
            }

            float labelMax = detail is null
                ? innerWidth
                : Math.Max(0f, innerWidth - detailWidth - 12f);
            string label = GothicUi.FitText(font, row.Label, labelMax, scale);

            ctx.Batch.DrawString(font, label, new Vector2(bounds.X, y), labelColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            if (detail is not null)
            {
                float detailX = bounds.Right - detailWidth;
                ctx.Batch.DrawString(font, detail, new Vector2(detailX, y), detailColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            }

            if (i < rows.Count - 1)
            {
                float ruleY = y + rowHeight - 3f;
                ctx.Batch.Draw(ctx.Pixel, new Rectangle(bounds.X, (int)ruleY, bounds.Width, 1), Color.White * 0.07f);
            }
        }
    }

    private void DrawScaledText(
        SpriteBatch batch, SpriteFont font, string text, Vector2 position, Color color, float scale, bool shadow)
    {
        if (shadow)
        {
            batch.DrawString(font, text, position + new Vector2(1, 1), Color.Black * 0.8f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        batch.DrawString(font, text, position, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private static void DrawRightAligned(
        SpriteBatch batch, SpriteFont font, string text, float rightX, float y, Color color, float scale, bool shadow)
    {
        float w = font.MeasureString(text).X * scale;
        Vector2 pos = new(rightX - w, y);
        if (shadow)
        {
            batch.DrawString(font, text, pos + new Vector2(1, 1), Color.Black * 0.8f, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
        }

        batch.DrawString(font, text, pos, color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    private static void DrawCovered(
        UiRenderContext ctx, Texture2D texture, Rectangle destination, float verticalAnchor = 0.5f)
    {
        float scaleX = (float)destination.Width / texture.Width;
        float scaleY = (float)destination.Height / texture.Height;
        float scale = Math.Max(scaleX, scaleY);
        int sourceWidth = Math.Min(texture.Width, (int)Math.Ceiling(destination.Width / scale));
        int sourceHeight = Math.Min(texture.Height, (int)Math.Ceiling(destination.Height / scale));
        int sourceX = Math.Max(0, (texture.Width - sourceWidth) / 2);
        int sourceY = Math.Clamp(
            (int)MathF.Round((texture.Height - sourceHeight) * Math.Clamp(verticalAnchor, 0f, 1f)),
            0,
            Math.Max(0, texture.Height - sourceHeight));
        ctx.Batch.Draw(
            texture, destination,
            new Rectangle(sourceX, sourceY, sourceWidth, sourceHeight),
            Color.White);
    }

    private Texture2D? ResolveMemberPortrait(Character member)
    {
        string path;
        try
        {
            path = PortraitCatalog.CharacterPortraitKey(member);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (KeyNotFoundException)
        {
            return null;
        }

        string cacheKey = $"{_host.Assets.Root}|{path}";
        if (!_characterArtCache.TryGetValue(cacheKey, out Texture2D? art))
        {
            art = _host.Assets.LoadTexture(path);
            _characterArtCache[cacheKey] = art;
        }

        return art;
    }

    private int ActiveCount() => _host.TownState.Party?.Active.Count ?? 0;

    private IReadOnlyList<Character> ActiveMembers() =>
        _host.TownState.Party?.Active ?? [];

    private static string DescribeSlotItem(Character member, string slot)
    {
        string? itemId = CurrentSlot(member.Equipment, slot);
        if (itemId is null)
        {
            return Loc.Get("Equip_EmptySlot");
        }

        ItemDef? item = TryResolveItem(itemId);
        if (item is null)
        {
            return itemId;
        }

        string bonus = FormatBonus(item.Bonus);
        return bonus.Length > 0 ? Loc.Format("Equip_SlotItemWithBonus", item.Name, bonus) : item.Name;
    }

    private static string ItemRowText(ItemDef item, int qty)
    {
        string bonus = FormatBonus(item.Bonus);
        return Loc.Format("Equip_ItemRow", item.Name, item.Tier, bonus.Length > 0 ? bonus : "—", qty);
    }

    private static string? CurrentSlot(CharacterEquipment equipment, string slot) => slot switch
    {
        "weapon" => equipment.Weapon,
        "shield" => equipment.Shield,
        "head" => equipment.Head,
        "armor" => equipment.Armor,
        "accessory" => equipment.Accessory,
        _ => null,
    };

    private static string ItemName(string itemId) => TryResolveItem(itemId)?.Name ?? itemId;

    private static ItemDef? TryResolveItem(string itemId)
    {
        try
        {
            return ItemCatalog.ById(itemId);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static ClassDef? TryResolveClass(string classId)
    {
        try
        {
            return ClassTree.ById(classId);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static DerivedStats? TryDerive(Character member)
    {
        try
        {
            return Progression.Derive(member);
        }
        catch (KeyNotFoundException)
        {
            return null;
        }
    }

    private static string FormatBonus(ItemBonus? bonus)
    {
        if (bonus is null)
        {
            return "";
        }

        var parts = new List<string>(8);
        AppendBonusPart(parts, Loc.Get("Equip_BonusAtk"), bonus.Atk);
        AppendBonusPart(parts, Loc.Get("Equip_BonusDef"), bonus.Def);
        AppendBonusPart(parts, Loc.Get("Equip_BonusStr"), bonus.Str);
        AppendBonusPart(parts, Loc.Get("Equip_BonusVit"), bonus.Vit);
        AppendBonusPart(parts, Loc.Get("Equip_BonusInt"), bonus.Int);
        AppendBonusPart(parts, Loc.Get("Equip_BonusWis"), bonus.Wis);
        AppendBonusPart(parts, Loc.Get("Equip_BonusAgi"), bonus.Agi);
        AppendBonusPart(parts, Loc.Get("Equip_BonusLuc"), bonus.Luc);
        return string.Join(" ", parts);
    }

    private static void AppendBonusPart(List<string> parts, string name, int value)
    {
        if (value != 0)
        {
            parts.Add(value > 0
                ? Loc.Format("Equip_BonusPositive", name, value)
                : Loc.Format("Equip_BonusNegative", name, Math.Abs(value)));
        }
    }
}
