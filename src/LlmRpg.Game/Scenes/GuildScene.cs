using LlmRpg.Core.Themes;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

// Guild Hall: reserves (left) and active party (right), hire / Quest
// Journal / Guildmaster talk rows in the reserves column, then per-member
// Actions, Rename and ClassChange modes. Successful ops replace
// TownState.Party and Autosave(); rejected ops toast and leave it untouched.
// Input: every widget is fed every frame, but handlers gate on _frameMode
// (the frame's starting mode) so one press causes at most one transition;
// _acceptActivations drops frame 1, and _resumeResync resyncs edges after
// a pushed subscene pops (its Esc may still be held).

/// <summary>Guild Hall: reserves/active lists, hire, journal, talk, and per-member actions.</summary>
public sealed class GuildScene : ITownScene
{

    private const int Margin = 16;
    private const int TitleGap = 4;
    private const int FlavorGap = 12;
    private const int LabelGap = 4;
    private const int ColumnGap = 12;
    private const int SubWidth = 480;
    private const int FieldHeight = 36;
    private const int ToastRows = 2;
    private const int ToastGap = 8;

    // Fallback line height when the host font failed to load (Draw then clears only).
    private const int EstimatedLineHeight = 22;

    private static string TitleText => ThemePackRegistry.Current.Town.Location("guild").Label;
    private static string FlavorText => ThemePackRegistry.Current.Town.Location("guild").Flavor;
    private static string ReservesLabel => Loc.Get("Guild_ReservesLabel");
    private static string ActiveLabel => Loc.Get("Guild_ActiveLabel");
    private static string HireRowText => Loc.Get("Guild_HireRow");
    private static string JournalRowText => Loc.Get("Guild_JournalRow");
    private static string GuildmasterRowText => Loc.Get("Guild_GuildmasterRow");
    private static string NoReservesText => Loc.Get("Guild_NoReserves");
    private static string NoEligibleClassText => Loc.Get("Guild_NoEligibleClass");

    private static string RecruitRowText => Loc.Get("Guild_RecruitRow");
    private static string DismissRowText => Loc.Get("Guild_DismissRow");
    private static string RenameRowText => Loc.Get("Guild_RenameRow");
    private static string ClassChangeRowText => Loc.Get("Guild_ClassChangeRow");

    private static string ListHintText => Loc.Get("Guild_HintList");
    private static string ActionsHintText => Loc.Get("Guild_HintActions");
    private static string RenameHintText => Loc.Get("Guild_HintRename");
    private static string ClassChangeHintText => Loc.Get("Guild_HintClassChange");

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private enum GuildMode
    {
        List,
        Actions,
        Rename,
        ClassChange,
    }

    private enum GuildPanel
    {
        Reserves,
        Active,
    }

    private readonly TownGame _host;

    private PartyFile _party;

    private readonly int _band;
    private readonly int _labelY;

    private readonly MenuList _reserves;
    private readonly MenuList _active;
    private readonly MenuList _actions;
    private readonly MenuList _classes;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;

    private TextInput _renameInput = null!;
    private readonly Rectangle _renameBounds;

    private int _hireRowIndex;

    private int _journalRowIndex;

    private int _talkRowIndex;

    private IReadOnlyList<ClassDef> _classTargets = [];

    private GuildMode _mode = GuildMode.List;
    private GuildPanel _panel = GuildPanel.Reserves;

    // Starting mode of the current frame: handlers gate on this, not _mode, so a switch
    // inside an earlier-fed widget cannot let a later-fed widget act on the same Enter.
    private GuildMode _frameMode = GuildMode.List;

    private string? _targetId;

    private bool _acceptActivations;

    private KeyboardState _previousKeyboard = new();

    // Raised on every pushed subscene: its pop key may still be held on the resume frame
    // and would otherwise read as a fresh edge against frozen bookkeeping (phantom double-pop).
    private bool _resumeResync;

    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>Always false: List-mode Esc pops to town; the scene never exits the game.</summary>
    public bool ExitRequested => false;

    /// <summary>Requires a loaded TownState (Meta + Party); a null is a host bug, not player input.</summary>
    public GuildScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);

        _host = host;

        CampaignMeta meta = host.TownState.Meta
            ?? throw new InvalidOperationException(
                "TownState.Meta is null — the host must load a campaign before town pushes GuildScene (a host bug, not player input).");
        _party = host.TownState.Party
            ?? throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before town pushes GuildScene (a host bug, not player input).");

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int flavorY = Margin + _band + TitleGap;
        _labelY = flavorY + _band + FlavorGap;
        int listY = _labelY + _band + LabelGap;

        int toastBottom = VirtualScreen.Height - Margin - _band - ToastGap;
        int toastTop = toastBottom - ToastRows * _band;

        int columnWidth = (VirtualScreen.Width - 2 * Margin - ColumnGap) / 2;
        int rightX = Margin + columnWidth + ColumnGap;
        int listHeight = Math.Max(_band, toastTop - ToastGap - listY);

        _reserves = new MenuList(new Rectangle(Margin, listY, columnWidth, listHeight), []);
        _reserves.Activated += OnReservesActivated;

        _active = new MenuList(new Rectangle(rightX, listY, columnWidth, listHeight), []);
        _active.Activated += OnActiveActivated;

        int subX = (VirtualScreen.Width - SubWidth) / 2;
        _actions = new MenuList(new Rectangle(subX, listY, SubWidth, listHeight), []);
        _actions.Activated += OnActionsActivated;

        _classes = new MenuList(new Rectangle(subX, listY, SubWidth, listHeight), []);
        _classes.Activated += OnClassesActivated;

        _renameBounds = new Rectangle(subX, listY, SubWidth, FieldHeight);
        _renameInput = new TextInput(_renameBounds);

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            ListHintText);

        _toasts = new ToastStack(
            new Rectangle(Margin, toastTop, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        RebuildLists();
    }

    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "guild");
    }

    /// <summary>Feeds widgets in promotion order (classes, actions, reserves, active); one transition per frame.</summary>
    public void Update(KeyboardState keyboard)
    {
        _frameMode = _mode;

        if (_resumeResync)
        {
            _resumeResync = false;
            _previousKeyboard = keyboard;
            if (_host.TownState.Party is PartyFile liveParty && !ReferenceEquals(liveParty, _party))
            {
                _party = liveParty;
                RebuildLists();
            }
        }

        Feed(_classes, _mode == GuildMode.ClassChange, keyboard);
        Feed(_actions, _mode == GuildMode.Actions, keyboard);
        Feed(_reserves, _mode == GuildMode.List && _panel == GuildPanel.Reserves, keyboard);
        Feed(_active, _mode == GuildMode.List && _panel == GuildPanel.Active, keyboard);

        _acceptActivations = true;

        switch (_mode)
        {
            case GuildMode.List:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
                {
                    _panel = GuildPanel.Reserves;
                }
                else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
                {
                    _panel = GuildPanel.Active;
                }

                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    _host.PopScene();
                }

                break;

            case GuildMode.Actions:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(GuildMode.List);
                }

                break;

            case GuildMode.Rename:
                _renameInput.Update(keyboard);
                break;

            case GuildMode.ClassChange:
                if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
                {
                    SetMode(GuildMode.Actions);
                }

                break;
        }

        _reserves.Focused = _mode == GuildMode.List && _panel == GuildPanel.Reserves;
        _active.Focused = _mode == GuildMode.List && _panel == GuildPanel.Active;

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

        DrawTitleFlavorPanel(ctx);
        DrawCentered(ctx, TitleText, Margin, UiKit.PrimaryTextColor);
        DrawCentered(ctx, FlavorText, Margin + _band + TitleGap, UiKit.DetailTextColor);

        switch (_mode)
        {
            case GuildMode.List:
                DrawList(ctx);
                break;

            case GuildMode.Actions:
                DrawMemberHeader(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _actions.Bounds);
                _actions.Draw(ctx);
                break;

            case GuildMode.Rename:
                DrawRenameLabel(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _renameBounds);
                _renameInput.Draw(ctx);
                break;

            case GuildMode.ClassChange:
                DrawMemberHeader(ctx);
                TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _classes.Bounds);
                _classes.Draw(ctx);
                break;
        }

        DrawHintPanel(ctx);
        DrawToastPanel(ctx);
        _hint.Draw(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

    // Unfocused lists are still fed (fresh edge bookkeeping) but their selection is restored.
    private static void Feed(MenuList list, bool driven, KeyboardState keyboard)
    {
        if (driven)
        {
            list.Update(keyboard);
            return;
        }

        int selected = list.SelectedIndex;
        list.Update(keyboard);
        list.Select(selected);
    }

    private void SetMode(GuildMode mode)
    {
        _mode = mode;
        _hint.Text = HintText(mode);
    }

    private static string HintText(GuildMode mode) => mode switch
    {
        GuildMode.List => ListHintText,
        GuildMode.Actions => ActionsHintText,
        GuildMode.Rename => RenameHintText,
        GuildMode.ClassChange => ClassChangeHintText,
        _ => "",
    };

    private void DrawList(UiRenderContext ctx)
    {
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _reserves.Bounds);
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _active.Bounds);
        DrawColumnLabel(ctx, _reserves.Bounds, ReservesLabel);
        DrawColumnLabel(ctx, _active.Bounds, ActiveLabel);
        _reserves.Draw(ctx);
        _active.Draw(ctx);
    }

    // Bordered panel hugging the column label (text position unchanged:
    // Padding inset from the panel's left edge, 2 px vertical padding).
    private void DrawColumnLabel(UiRenderContext ctx, Rectangle bounds, string label)
    {
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(label).X) + 2 * UiKit.Padding;
        if (width > bounds.Width)
        {
            width = bounds.Width;
        }

        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(bounds.X, _labelY - 2, width, height), inflate: 0);
        ctx.Batch.DrawString(ctx.Font, label, new Vector2(bounds.X + UiKit.Padding, _labelY), UiKit.DetailTextColor);
    }

    private void DrawMemberHeader(UiRenderContext ctx)
    {
        Character? member = Target;
        if (member is null)
        {
            return;
        }

        DrawCenteredWithPanel(ctx, Loc.Format("Guild_MemberHeader", member.Name, member.Level, ClassName(member.ClassId)), _labelY, UiKit.PrimaryTextColor);
    }

    private void DrawRenameLabel(UiRenderContext ctx)
    {
        Character? member = Target;
        if (member is null)
        {
            return;
        }

        DrawCenteredWithPanel(ctx, Loc.Format("Guild_RenameLabel", member.Name), _labelY, UiKit.PrimaryTextColor);
    }

    // One bordered panel behind a centered line (text position unchanged:
    // Padding horizontal inset, 2 px vertical padding, width fitted to the
    // measured text and capped at the screen margins).
    private void DrawCenteredWithPanel(UiRenderContext ctx, string text, int y, Color color)
    {
        int maxWidth = VirtualScreen.Width - 2 * Margin;
        int width = (int)Math.Ceiling(ctx.Font.MeasureString(text).X) + 2 * UiKit.Padding;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        int x = width >= maxWidth ? Margin : (VirtualScreen.Width - width) / 2;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt, new Rectangle(x, y - 2, width, height), inflate: 0);
        DrawCentered(ctx, text, y, color);
    }

    // One bordered panel behind the title + flavor block (text positions
    // unchanged; the panel is fitted to the widest line, centered).
    private void DrawTitleFlavorPanel(UiRenderContext ctx)
    {
        if (TitleText.Length == 0 && FlavorText.Length == 0)
        {
            return;
        }

        int titleY = Margin;
        int flavorY = Margin + _band + TitleGap;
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
        int height = (flavorY - titleY + _band) + 2 * UiKit.Padding;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(x, titleY - UiKit.Padding, width, height), inflate: 0);
    }

    // Bordered panel hugging the hint line (HintStrip draws text only, at
    // Bounds.Bottom - LineSpacing from Bounds.X; the panel preserves that
    // with Padding horizontal inset and 2 px vertical padding).
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (_hint.Text.Length == 0)
        {
            return;
        }

        string displayed = UiKit.Ellipsize(ctx.Font, _hint.Text, _hint.Bounds.Width);
        if (displayed.Length == 0)
        {
            return;
        }

        int width = (int)Math.Ceiling(ctx.Font.MeasureString(displayed).X) + 2 * UiKit.Padding;
        int maxWidth = _hint.Bounds.Width + UiKit.Padding;
        if (width > maxWidth)
        {
            width = maxWidth;
        }

        int y = _hint.Bounds.Bottom - (int)Math.Ceiling((double)ctx.Font.LineSpacing) - 2;
        int height = (int)Math.Ceiling((double)ctx.Font.LineSpacing) + 4;
        TownChrome.DrawCardPanel(
            ctx.Batch, ctx.Pixel, _cardArt,
            new Rectangle(_hint.Bounds.X - UiKit.Padding, y, width, height), inflate: 0);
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

    private static void DrawCentered(UiRenderContext ctx, string text, int y, Color color)
    {
        float x = (VirtualScreen.Width - ctx.Font.MeasureString(text).X) / 2f;
        ctx.Batch.DrawString(ctx.Font, text, new Vector2(x, y), color);
    }

    private void RebuildLists()
    {
        PartyFile party = _party;

        var reserveRows = new List<MenuRow>(party.Reserves.Count + 4);
        foreach (Character reserve in party.Reserves)
        {
            reserveRows.Add(MemberRow(reserve));
        }

        if (party.Reserves.Count == 0)
        {
            reserveRows.Add(new MenuRow(NoReservesText, Dim: true));
        }

        reserveRows.Add(new MenuRow(HireRowText));
        _hireRowIndex = reserveRows.Count - 1;
        reserveRows.Add(new MenuRow(JournalRowText));
        _journalRowIndex = reserveRows.Count - 1;
        reserveRows.Add(new MenuRow(GuildmasterRowText));
        _talkRowIndex = reserveRows.Count - 1;
        _reserves.Rows = reserveRows;

        var activeRows = new List<MenuRow>(party.Active.Count);
        foreach (Character member in party.Active)
        {
            activeRows.Add(MemberRow(member));
        }

        _active.Rows = activeRows;
    }

    private static MenuRow MemberRow(Character member) =>
        new(member.Name, Loc.Format("Guild_MemberRowDetail", member.Level, ClassName(member.ClassId)));

    private static string ClassName(string classId)
    {
        try
        {
            return ClassTree.ById(classId).Name;
        }
        catch (KeyNotFoundException)
        {
            return classId;
        }
    }

    private void OnReservesActivated(int index)
    {
        if (_frameMode != GuildMode.List || _panel != GuildPanel.Reserves || !_acceptActivations)
        {
            return;
        }

        if (index == _hireRowIndex)
        {
            PushCreateCharacter();
            return;
        }

        if (index == _journalRowIndex)
        {
            PushJournal();
            return;
        }

        if (index == _talkRowIndex)
        {
            PushTalk("guildmaster");
            return;
        }

        if (index < 0 || index >= _party.Reserves.Count)
        {
            return;
        }

        EnterActions(_party.Reserves[index]);
    }

    private void PushTalk(string npcId)
    {
        _host.PushScene(new DialogScene(_host, npcId, TownChrome.LocationArtPath("guild")));
        _resumeResync = true;
    }

    private void PushJournal()
    {
        _host.PushScene(new QuestJournalScene(_host));
        _resumeResync = true;
    }

    private void OnActiveActivated(int index)
    {
        if (_frameMode != GuildMode.List || _panel != GuildPanel.Active || !_acceptActivations)
        {
            return;
        }

        if (index < 0 || index >= _party.Active.Count)
        {
            return;
        }

        EnterActions(_party.Active[index]);
    }

    private void OnActionsActivated(int index)
    {
        if (_frameMode != GuildMode.Actions || !_acceptActivations)
        {
            return;
        }

        Character? member = Target;
        if (member is null)
        {
            SetMode(GuildMode.List);
            return;
        }

        switch (index)
        {
            case 0:
                if (IsReserve(member.Id))
                {
                    Recruit(member);
                }
                else
                {
                    Dismiss(member);
                }

                break;

            case 1:
                EnterRename(member);
                break;

            case 2:
                EnterClassChange(member);
                break;
        }
    }

    private void OnClassesActivated(int index)
    {
        if (_frameMode != GuildMode.ClassChange || !_acceptActivations)
        {
            return;
        }

        Character? member = Target;
        if (member is null || index < 0 || index >= _classTargets.Count)
        {
            return;
        }

        ChangeClass(member, _classTargets[index]);
    }

    private void EnterActions(Character member)
    {
        _targetId = member.Id;

        _actions.Rows = IsReserve(member.Id)
            ? [new MenuRow(RecruitRowText), new MenuRow(RenameRowText), new MenuRow(ClassChangeRowText)]
            : [new MenuRow(DismissRowText), new MenuRow(RenameRowText), new MenuRow(ClassChangeRowText)];
        _actions.Select(0);

        SetMode(GuildMode.Actions);
    }

    private void EnterRename(Character member)
    {
        _targetId = member.Id;

        _renameInput = new TextInput(_renameBounds, member.Name);
        _renameInput.Confirmed += OnRenameConfirmed;
        _renameInput.Cancelled += OnRenameCancelled;

        SetMode(GuildMode.Rename);
    }

    private void OnRenameConfirmed(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            _toasts.Add(Loc.Get("Guild_ToastNameBlank"));
            return;
        }

        Character? member = Target;
        if (_targetId is null || member is null)
        {
            SetMode(GuildMode.Actions);
            return;
        }

        string id = member.Id;
        string newName = value.Trim();

        if (Commit(() => WithCharacter(_party, id, CharacterRoll.Rename(member, newName))))
        {
            _toasts.Add(Loc.Format("Guild_ToastRenamed", newName));
            SetMode(GuildMode.Actions);
        }
    }

    private void OnRenameCancelled() => SetMode(GuildMode.Actions);

    private void EnterClassChange(Character member)
    {
        _targetId = member.Id;
        _classTargets = ClassChangeTargets(member);

        var rows = new List<MenuRow>(_classTargets.Count);
        foreach (ClassDef target in _classTargets)
        {
            rows.Add(new MenuRow(target.Name, Loc.Format("Guild_ClassRowDetail", target.Tier, target.MinLevel)));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(NoEligibleClassText, Dim: true));
        }

        _classes.Rows = rows;
        _classes.Select(0);

        SetMode(GuildMode.ClassChange);
    }

    private void Recruit(Character member)
    {
        string id = member.Id;
        if (Commit(() => PartyOps.RecruitToActive(_party, id)))
        {
            _toasts.Add(Loc.Format("Guild_ToastRecruited", member.Name));
            SetMode(GuildMode.List);
        }
    }

    private void Dismiss(Character member)
    {
        string id = member.Id;
        if (Commit(() => PartyOps.Dismiss(_party, id)))
        {
            _toasts.Add(Loc.Format("Guild_ToastDismissed", member.Name));
            SetMode(GuildMode.List);
        }
    }

    private void PushCreateCharacter()
    {
        _host.PushScene(new CharacterCreationScene(_host, message => _toasts.Add(message)));
        _resumeResync = true;
    }

    private void ChangeClass(Character member, ClassDef target)
    {
        string id = member.Id;
        string targetName = target.Name;

        if (Commit(() => WithCharacter(_party, id, ClassChange.Change(member, target.Id))))
        {
            _toasts.Add(Loc.Format("Guild_ToastClassChanged", member.Name, targetName));
            SetMode(GuildMode.Actions);
        }
    }

    private static IReadOnlyList<ClassDef> ClassChangeTargets(Character member)
    {
        var candidates = new List<ClassDef>();

        foreach (ClassDef branch in ClassTree.BranchesOf(member.ClassId))
        {
            candidates.Add(branch);
        }

        ClassDef? elite = ClassTree.EliteOf(member.ClassId);
        if (elite is not null)
        {
            candidates.Add(elite);
        }

        var eligible = new List<ClassDef>(candidates.Count);
        foreach (ClassDef target in candidates)
        {
            if (ClassTree.CanChangeTo(member.ClassId, target.Id, member.Level))
            {
                eligible.Add(target);
            }
        }

        return eligible;
    }

    // Pure op first: only on success replace TownState.Party, Autosave(), and rebuild.
    private bool Commit(Func<PartyFile> op)
    {
        try
        {
            PartyFile next = op();

            _party = next;
            _host.TownState.Party = next;
            _host.Autosave();
            RebuildLists();
            return true;
        }
        catch (InvalidOperationException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
        catch (ArgumentException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
        catch (KeyNotFoundException ex)
        {
            _toasts.Add(ex.Message);
            return false;
        }
    }

    private static PartyFile WithCharacter(PartyFile party, string id, Character replacement)
    {
        for (int i = 0; i < party.Active.Count; i++)
        {
            if (party.Active[i].Id == id)
            {
                List<Character> active = new(party.Active);
                active[i] = replacement;
                return new PartyFile(active, new List<Character>(party.Reserves));
            }
        }

        for (int i = 0; i < party.Reserves.Count; i++)
        {
            if (party.Reserves[i].Id == id)
            {
                List<Character> reserves = new(party.Reserves);
                reserves[i] = replacement;
                return new PartyFile(new List<Character>(party.Active), reserves);
            }
        }

        throw new InvalidOperationException(
            $"Unknown character id '{id}' — the guild op lost its target between the row build and the commit (a logic bug, not player input).");
    }

    private Character? Target => _targetId is null ? null : FindCharacter(_targetId);

    private Character? FindCharacter(string id)
    {
        foreach (Character member in _party.Active)
        {
            if (member.Id == id)
            {
                return member;
            }
        }

        foreach (Character reserve in _party.Reserves)
        {
            if (reserve.Id == id)
            {
                return reserve;
            }
        }

        return null;
    }

    private bool IsReserve(string id)
    {
        foreach (Character reserve in _party.Reserves)
        {
            if (reserve.Id == id)
            {
                return true;
            }
        }

        return false;
    }
}
