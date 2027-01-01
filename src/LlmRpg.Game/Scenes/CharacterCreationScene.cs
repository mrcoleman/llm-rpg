using LlmRpg.Core.Assets;
using LlmRpg.Core.Classes;
using LlmRpg.Core.Models;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

/// <summary>
/// The guild's create-character flow: name, race, base class, gender,
/// 10-point stat allocation (max 5 per stat) and theme portrait picker.
/// </summary>
public sealed class CharacterCreationScene : ITownScene
{
    private const int Margin = 16;
    private const int TitlePlaqueY = 12;
    private const int TitlePlaqueHeight = 36;
    private const int StepLabelY = 56;
    private const int PanelTop = 92;
    private const int PanelBottom = 534;
    private const int PanelX = 112;
    private const int PanelWidth = 800;
    private const int ListWidth = 540;
    private const int PortraitListWidth = 340;
    private const int FieldWidth = 480;
    private const int FieldHeight = 36;
    private const int ToastRows = 2;

    private const int FrameCornerOuter = 44;
    private const int FrameCornerPanel = 24;
    private const int FrameCornerPlaque = 14;
    private const int FrameCornerPortrait = 28;

    private const float TitleScale = 0.86f;
    private const float HintScale = 0.60f;
    private const float RowScale = 0.76f;

    private const int EstimatedLineHeight = 22;

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private static readonly Rectangle OuterBounds = new(8, 8, VirtualScreen.Width - 16, VirtualScreen.Height - 26);
    private static readonly Rectangle TitlePlaqueBounds = new((VirtualScreen.Width - 340) / 2, TitlePlaqueY, 340, TitlePlaqueHeight);
    private static readonly Rectangle PanelBounds = new(PanelX, PanelTop, PanelWidth, PanelBottom - PanelTop);

    private enum CreateStep
    {
        Name,
        Race,
        Class,
        Gender,
        Stats,
        Portrait,
    }

    private static readonly string[] StatIds = ["str", "vit", "int", "wis", "agi", "luc"];
    private static readonly string[] StatLabelKeys =
    [
        "CharacterCreation_StatStr",
        "CharacterCreation_StatVit",
        "CharacterCreation_StatInt",
        "CharacterCreation_StatWis",
        "CharacterCreation_StatAgi",
        "CharacterCreation_StatLuc",
    ];

    private readonly TownGame _host;
    private readonly Action<string>? _onCreated;
    private readonly int _band;

    private readonly MenuList _raceMenu;
    private readonly MenuList _classMenu;
    private readonly MenuList _genderMenu;
    private readonly MenuList _portraitMenu;
    private readonly TextInput _nameInput;
    private readonly HintStrip _hint;
    private readonly ToastStack _toasts;
    private readonly Rectangle _portraitListBounds;
    private readonly Rectangle _portraitPreviewBounds;

    private CreateStep _step = CreateStep.Name;
    private CreateStep _frameStep = CreateStep.Name;

    private string _name = "";
    private string _raceId = "";
    private string _classId = "";
    private string _genderId = "";
    private IReadOnlyList<string> _portraitOptions = [];
    private string? _selectedPortrait;

    private readonly int[] _allocated = new int[6];
    private int _statCursor;

    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;
    private readonly Dictionary<string, Texture2D?> _portraitTextures = [];

    private KeyboardState _previousKeyboard = new();
    private bool _acceptActivations;
    private bool _resumeResync = true;

    public bool ExitRequested => false;

    public CharacterCreationScene(TownGame host, Action<string>? onCreated = null)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (host.TownState.Party is null)
        {
            throw new InvalidOperationException(
                "TownState.Party is null — the host must load a campaign before pushing CharacterCreationScene.");
        }

        _host = host;
        _onCreated = onCreated;

        SpriteFont? font = host.Font;
        float lineHeight = font is not null ? font.LineSpacing + 2 : EstimatedLineHeight;
        _band = (int)Math.Ceiling(lineHeight);

        int listTop = PanelTop + 98;
        int listHeight = Math.Max(_band * 3, 220);
        int listX = (VirtualScreen.Width - ListWidth) / 2;
        int portraitListX = PanelBounds.X + 28;
        int previewX = PanelBounds.Right - 328;

        _raceMenu = new MenuList(new Rectangle(listX, listTop, ListWidth, listHeight), BuildRaceRows());
        _raceMenu.Activated += OnRaceActivated;

        _classMenu = new MenuList(new Rectangle(listX, listTop, ListWidth, listHeight), BuildClassRows());
        _classMenu.Activated += OnClassActivated;

        _genderMenu = new MenuList(new Rectangle(listX, listTop, ListWidth, listHeight), BuildGenderRows());
        _genderMenu.Activated += OnGenderActivated;

        _portraitListBounds = new Rectangle(portraitListX, listTop, PortraitListWidth, listHeight);
        _portraitPreviewBounds = new Rectangle(previewX, PanelTop + 92, 300, 300);
        _portraitMenu = new MenuList(_portraitListBounds, []);
        _portraitMenu.Activated += OnPortraitActivated;

        Rectangle fieldBounds = new((VirtualScreen.Width - FieldWidth) / 2, PanelTop + 150, FieldWidth, FieldHeight);
        _nameInput = new TextInput(fieldBounds);
        _nameInput.Confirmed += OnNameConfirmed;
        _nameInput.Cancelled += OnNameCancelled;

        _hint = new HintStrip(
            new Rectangle(Margin, 0, VirtualScreen.Width - 2 * Margin, VirtualScreen.Height - Margin - 8),
            "");
        _toasts = new ToastStack(
            new Rectangle(Margin, PanelBottom - ToastRows * _band, VirtualScreen.Width - 2 * Margin, ToastRows * _band),
            ToastRows);

        UpdateHint();
    }

    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        _cardArt = HeroCardArt.Load(_host.Assets);
        _backdrop = TownChrome.LoadLocation(_host.Assets, "guild");

        // Preload every portrait option the theme offers for any available
        // race × gender × base class combination (present files only; missing
        // paths stay null and render the placeholder).
        ThemePack pack = ThemePackRegistry.Current;
        foreach (RaceDef race in pack.Races)
        {
            foreach (string gender in CharacterRoll.Genders)
            {
                foreach (ClassDef baseClass in pack.Classes.Where(c => c.Tier == "base"))
                {
                    IReadOnlyList<string> options;
                    try
                    {
                        options = PortraitCatalog.CharacterPortraitOptions(race.Id, gender, baseClass.Id);
                    }
                    catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
                    {
                        continue;
                    }

                    foreach (string path in options)
                    {
                        if (!_portraitTextures.ContainsKey(path))
                        {
                            _portraitTextures[path] = _host.Assets.LoadTexture(path);
                        }
                    }
                }
            }
        }
    }

    public void Update(KeyboardState keyboard)
    {
        _frameStep = _step; // handlers gate on the frame's starting step (one transition per frame)

        if (_resumeResync)
        {
            _resumeResync = false;
            _previousKeyboard = keyboard;
        }

        // Feed every input widget every frame, focused by the frame's
        // starting step (so a held key across a step transition sees fresh
        // bookkeeping and cannot phantom-activate the promoted widget).
        Feed(_raceMenu, _frameStep == CreateStep.Race, keyboard);
        Feed(_classMenu, _frameStep == CreateStep.Class, keyboard);
        Feed(_genderMenu, _frameStep == CreateStep.Gender, keyboard);
        Feed(_portraitMenu, _frameStep == CreateStep.Portrait, keyboard);
        _nameInput.Focused = _frameStep == CreateStep.Name;
        _nameInput.Update(keyboard);

        _acceptActivations = true; // frame 2+ accepts — the born-mid-flow gate

        if (_frameStep == CreateStep.Stats && _step == CreateStep.Stats)
        {
            UpdateStats(keyboard);
        }
        else if (_frameStep != CreateStep.Name && _frameStep == _step
            && UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            BackStep();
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
        TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, PanelBounds, inflate: 0, corner: FrameCornerPanel);
        DrawTitlePlaque(ctx);
        DrawStepHeader(ctx);

        switch (_step)
        {
            case CreateStep.Name:
                DrawNameStep(ctx);
                break;
            case CreateStep.Race:
                TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, _raceMenu.Bounds);
                _raceMenu.Draw(ctx);
                break;
            case CreateStep.Class:
                TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, _classMenu.Bounds);
                _classMenu.Draw(ctx);
                break;
            case CreateStep.Gender:
                TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, _genderMenu.Bounds);
                _genderMenu.Draw(ctx);
                break;
            case CreateStep.Stats:
                DrawStatsStep(ctx);
                break;
            case CreateStep.Portrait:
                DrawPortraitStep(ctx);
                break;
        }

        DrawHintPanel(ctx);
        GothicUi.DrawKeyHint(
            batch, font, _hint.Text,
            new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height),
            VirtualScreen.Height - 22, HintScale);
        DrawToastPanel(ctx);
        _toasts.Draw(ctx);
        batch.End();
    }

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

    private void SetStep(CreateStep step)
    {
        _step = step;
        UpdateHint();
    }

    private void BackStep()
    {
        switch (_step)
        {
            case CreateStep.Race:
                SetStep(CreateStep.Name);
                break;
            case CreateStep.Class:
                SetStep(CreateStep.Race);
                break;
            case CreateStep.Gender:
                SetStep(CreateStep.Class);
                break;
            case CreateStep.Stats:
                SetStep(CreateStep.Gender);
                break;
            case CreateStep.Portrait:
                SetStep(CreateStep.Stats);
                break;
            default:
                _host.PopScene();
                break;
        }
    }

    private void UpdateHint()
    {
        _hint.Text = _step switch
        {
            CreateStep.Name => Loc.Get("CharacterCreation_HintName"),
            CreateStep.Race => Loc.Get("CharacterCreation_HintRace"),
            CreateStep.Class => Loc.Get("CharacterCreation_HintClass"),
            CreateStep.Gender => Loc.Get("CharacterCreation_HintGender"),
            CreateStep.Stats => Loc.Get("CharacterCreation_HintStats"),
            CreateStep.Portrait => Loc.Get("CharacterCreation_HintPortrait"),
            _ => "",
        };
    }

    private void OnNameConfirmed(string value)
    {
        if (!_acceptActivations || _frameStep != CreateStep.Name)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            _toasts.Add(Loc.Get("CharacterCreation_ToastBlankName"));
            return;
        }

        _name = value.Trim();
        SetStep(CreateStep.Race);
    }

    private void OnNameCancelled()
    {
        if (_acceptActivations && _frameStep == CreateStep.Name)
        {
            _host.PopScene();
        }
    }

    private void OnRaceActivated(int index)
    {
        if (!_acceptActivations || _frameStep != CreateStep.Race || _step != CreateStep.Race)
        {
            return;
        }

        IReadOnlyList<RaceDef> races = ThemePackRegistry.Current.Races;
        if (index < 0 || index >= races.Count)
        {
            return;
        }

        _raceId = races[index].Id;
        SetStep(CreateStep.Class);
    }

    private void OnClassActivated(int index)
    {
        if (!_acceptActivations || _frameStep != CreateStep.Class || _step != CreateStep.Class)
        {
            return;
        }

        IReadOnlyList<ClassDef> classes = BaseClasses();
        if (index < 0 || index >= classes.Count)
        {
            return;
        }

        _classId = classes[index].Id;
        SetStep(CreateStep.Gender);
    }

    private void OnGenderActivated(int index)
    {
        if (!_acceptActivations || _frameStep != CreateStep.Gender || _step != CreateStep.Gender)
        {
            return;
        }

        if (index < 0 || index >= CharacterRoll.Genders.Count)
        {
            return;
        }

        _genderId = CharacterRoll.Genders[index];
        _statCursor = 0;
        SetStep(CreateStep.Stats);
    }

    private void UpdateStats(KeyboardState keyboard)
    {
        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            SetStep(CreateStep.Gender);
            return;
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Up))
        {
            _statCursor = (_statCursor - 1 + StatIds.Length) % StatIds.Length;
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Down))
        {
            _statCursor = (_statCursor + 1) % StatIds.Length;
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
        {
            if (_allocated[_statCursor] > 0)
            {
                _allocated[_statCursor]--;
            }
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
        {
            if (RemainingPoints() > 0 && _allocated[_statCursor] < CharacterRoll.MaxStatPointsPerStat)
            {
                _allocated[_statCursor]++;
            }
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter))
        {
            int remaining = RemainingPoints();
            if (remaining > 0)
            {
                _toasts.Add(Loc.Format("CharacterCreation_ToastSpendAll", CharacterRoll.StatPointBudget, remaining));
                return;
            }

            EnterPortrait();
        }
    }

    private void EnterPortrait()
    {
        try
        {
            _portraitOptions = PortraitCatalog.CharacterPortraitOptions(_raceId, _genderId, _classId);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
        {
            _portraitOptions = [];
        }

        var rows = new List<MenuRow>(_portraitOptions.Count);
        for (int i = 0; i < _portraitOptions.Count; i++)
        {
            string fileName = Path.GetFileNameWithoutExtension(_portraitOptions[i]);
            rows.Add(new MenuRow(Loc.Format("CharacterCreation_PortraitOption", i + 1), fileName));
        }

        if (rows.Count == 0)
        {
            rows.Add(new MenuRow(Loc.Get("CharacterCreation_NoPortraitAvailable"), Dim: true));
        }

        _portraitMenu.Rows = rows;
        _portraitMenu.Select(0);
        _selectedPortrait = _portraitOptions.Count > 0 ? _portraitOptions[0] : null;
        SetStep(CreateStep.Portrait);
    }

    private void OnPortraitActivated(int index)
    {
        if (!_acceptActivations || _frameStep != CreateStep.Portrait || _step != CreateStep.Portrait)
        {
            return;
        }

        if (index < 0 || index >= _portraitOptions.Count)
        {
            return;
        }

        _selectedPortrait = _portraitOptions[index];
        FinishCreation();
    }

    private void FinishCreation()
    {
        PartyFile? party = _host.TownState.Party;
        if (party is null)
        {
            _toasts.Add(Loc.Get("CharacterCreation_ToastNoCampaign"));
            return;
        }

        try
        {
            var bonus = new CharacterStatBonus(
                _allocated[0], _allocated[1], _allocated[2], _allocated[3], _allocated[4], _allocated[5]);
            string id = PartyOps.NextFreeId(party);
            Character created = CharacterRoll.Create(
                id, _name, _raceId, _classId, _genderId, bonus, _selectedPortrait);
            PartyFile next = PartyOps.AddCharacter(party, created);

            _host.TownState.Party = next;
            _host.Autosave();
            _onCreated?.Invoke(Loc.Format("CharacterCreation_Created", created.Name));
            _host.PopScene();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            _toasts.Add(ex.Message);
        }
    }

    private int RemainingPoints()
    {
        int spent = 0;
        foreach (int points in _allocated)
        {
            spent += points;
        }

        return CharacterRoll.StatPointBudget - spent;
    }

    private static IReadOnlyList<MenuRow> BuildRaceRows()
    {
        var rows = new List<MenuRow>();
        foreach (RaceDef race in ThemePackRegistry.Current.Races)
        {
            rows.Add(new MenuRow(race.Name, FormatModifiers(race.Modifiers)));
        }

        return rows;
    }

    private static IReadOnlyList<MenuRow> BuildClassRows()
    {
        var rows = new List<MenuRow>();
        foreach (ClassDef cls in BaseClasses())
        {
            rows.Add(new MenuRow(cls.Name, Loc.Format("CharacterCreation_ClassStats", cls.BaseHp, cls.BaseTp)));
        }

        return rows;
    }

    private static IReadOnlyList<MenuRow> BuildGenderRows()
    {
        var rows = new List<MenuRow>();
        foreach (string gender in CharacterRoll.Genders)
        {
            rows.Add(new MenuRow(char.ToUpperInvariant(gender[0]) + gender[1..]));
        }

        return rows;
    }

    private static IReadOnlyList<ClassDef> BaseClasses() =>
        ThemePackRegistry.Current.Classes.Where(c => c.Tier == "base").ToArray();

    private static string FormatModifiers(ClassGrowth modifiers)
    {
        var parts = new List<string>(6);
        AppendMod(parts, Loc.Get("CharacterCreation_StatStr"), modifiers.Str);
        AppendMod(parts, Loc.Get("CharacterCreation_StatVit"), modifiers.Vit);
        AppendMod(parts, Loc.Get("CharacterCreation_StatInt"), modifiers.Int);
        AppendMod(parts, Loc.Get("CharacterCreation_StatWis"), modifiers.Wis);
        AppendMod(parts, Loc.Get("CharacterCreation_StatAgi"), modifiers.Agi);
        AppendMod(parts, Loc.Get("CharacterCreation_StatLuc"), modifiers.Luc);
        return parts.Count == 0 ? Loc.Get("CharacterCreation_Balanced") : string.Join(" ", parts);
    }

    private static void AppendMod(List<string> parts, string name, int value)
    {
        if (value != 0)
        {
            parts.Add(value > 0
                ? Loc.Format("CharacterCreation_ModifierPositive", name, value)
                : Loc.Format("CharacterCreation_ModifierNegative", name, Math.Abs(value)));
        }
    }

    private void DrawTitlePlaque(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        Rectangle plaque = TitlePlaqueBounds;
        ctx.Batch.Draw(ctx.Pixel, plaque, new Color(10, 13, 19) * 0.96f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, plaque, FrameCornerPlaque);

        string title = Loc.Get("CharacterCreation_Title");
        float w = font.MeasureString(title).X * TitleScale;
        float h = font.LineSpacing * TitleScale;
        Vector2 pos = new(plaque.X + ((plaque.Width - w) / 2f), plaque.Y + ((plaque.Height - h) / 2f));
        ctx.Batch.DrawString(font, title, pos + new Vector2(1, 1), Color.Black * 0.75f, 0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(font, title, pos, GothicUi.GoldBright, 0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
    }

    private void DrawStepHeader(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        string stepLabel = _step switch
        {
            CreateStep.Name => Loc.Get("CharacterCreation_StepName"),
            CreateStep.Race => Loc.Get("CharacterCreation_StepRace"),
            CreateStep.Class => Loc.Get("CharacterCreation_StepClass"),
            CreateStep.Gender => Loc.Get("CharacterCreation_StepGender"),
            CreateStep.Stats => Loc.Get("CharacterCreation_StepStats"),
            CreateStep.Portrait => Loc.Get("CharacterCreation_StepPortrait"),
            _ => "",
        };

        // The step label sits above PanelBounds, so it needs its own plaque;
        // the title/subtitle below are inside the bordered PanelBounds.
        DrawCenteredPlaque(ctx, stepLabel, StepLabelY, 0.72f, GothicUi.GoldMid);

        string title = _step switch
        {
            CreateStep.Name => Loc.Get("CharacterCreation_ChooseName"),
            CreateStep.Race => Loc.Get("CharacterCreation_ChooseRace"),
            CreateStep.Class => Loc.Get("CharacterCreation_ChooseClass"),
            CreateStep.Gender => Loc.Get("CharacterCreation_ChooseGender"),
            CreateStep.Stats => Loc.Get("CharacterCreation_DistributeStats"),
            CreateStep.Portrait => Loc.Get("CharacterCreation_ChoosePortrait"),
            _ => "",
        };
        const float titleScale = 0.82f;
        float tw = font.MeasureString(title).X * titleScale;
        ctx.Batch.DrawString(
            font, title,
            new Vector2((VirtualScreen.Width - tw) / 2f, PanelTop + 22),
            GothicUi.GoldBright, 0f, Vector2.Zero, titleScale, SpriteEffects.None, 0f);

        string subtitle = _step switch
        {
            CreateStep.Name => Loc.Get("CharacterCreation_SubtitleName"),
            CreateStep.Race => Loc.Get("CharacterCreation_SubtitleRace"),
            CreateStep.Class => Loc.Get("CharacterCreation_SubtitleClass"),
            CreateStep.Gender => Loc.Get("CharacterCreation_SubtitleGender"),
            CreateStep.Stats => Loc.Format(
                "CharacterCreation_SubtitleStats",
                CharacterRoll.StatPointBudget,
                CharacterRoll.MaxStatPointsPerStat,
                RemainingPoints()),
            CreateStep.Portrait => Loc.Get("CharacterCreation_SubtitlePortrait"),
            _ => "",
        };
        const float subScale = 0.62f;
        float sw = font.MeasureString(subtitle).X * subScale;
        ctx.Batch.DrawString(
            font, subtitle,
            new Vector2((VirtualScreen.Width - sw) / 2f, PanelTop + 56),
            GothicUi.MutedText, 0f, Vector2.Zero, subScale, SpriteEffects.None, 0f);
    }

    private void DrawNameStep(UiRenderContext ctx)
    {
        // Label plaque + the TextInput's own bordered box (UiKit.DrawBox).
        DrawCenteredPlaque(ctx, Loc.Get("CharacterCreation_NameLabel"), PanelTop + 108, 0.78f, GothicUi.Ivory);
        _nameInput.Draw(ctx);
    }

    private void DrawStatsStep(UiRenderContext ctx)
    {
        SpriteFont font = ctx.Font;
        CharacterAttributes baseline = BaselineAttributes();
        int[] baseValues = [baseline.Str, baseline.Vit, baseline.Int, baseline.Wis, baseline.Agi, baseline.Luc];

        int x = PanelBounds.X + 110;
        int width = PanelBounds.Width - 220;
        float y = PanelTop + 106;
        float rowHeight = Math.Max(34f, (_band * 0.72f) + 12f);
        int budget = CharacterRoll.StatPointBudget;
        int maxPerStat = CharacterRoll.MaxStatPointsPerStat;

        for (int i = 0; i < StatIds.Length; i++)
        {
            bool selected = i == _statCursor;
            Rectangle row = new(x, (int)y, width, Math.Max(1, (int)rowHeight - 4));
            if (selected)
            {
                ctx.Batch.Draw(ctx.Pixel, row, GothicUi.ChipFill * 0.92f);
                GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, row, 1, GothicUi.GoldBright * 0.8f);
            }
            else
            {
                ctx.Batch.Draw(ctx.Pixel, row, new Color(10, 13, 19) * 0.55f);
                GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, row, 1, UiKit.BorderColor);
            }

            const float scale = RowScale;
            float textY = row.Y + (row.Height - (font.LineSpacing * scale)) / 2f;
            Color labelColor = selected ? GothicUi.GoldBright : GothicUi.Ivory;

            ctx.Batch.DrawString(
                font, Loc.Get(StatLabelKeys[i]),
                new Vector2(row.X + 18, textY), labelColor, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);

            string breakdown = Loc.Format(
                "CharacterCreation_StatBreakdown",
                baseValues[i],
                _allocated[i],
                baseValues[i] + _allocated[i]);
            ctx.Batch.DrawString(
                font, breakdown,
                new Vector2(row.X + 108, textY), selected ? GothicUi.Ivory : GothicUi.MutedText,
                0f, Vector2.Zero, scale, SpriteEffects.None, 0f);

            // Allocation pips (0..5).
            int pipW = 14;
            int pipGap = 4;
            int pipsStart = row.Right - 22 - (maxPerStat * (pipW + pipGap)) + pipGap;
            for (int p = 0; p < maxPerStat; p++)
            {
                Rectangle pip = new(
                    pipsStart + p * (pipW + pipGap),
                    row.Y + (row.Height - 10) / 2,
                    pipW, 10);
                ctx.Batch.Draw(ctx.Pixel, pip, p < _allocated[i] ? GothicUi.GoldMid : new Color(46, 44, 44));
                GothicUi.DrawBorder(ctx.Batch, ctx.Pixel, pip, 1, new Color(10, 12, 16) * 0.7f);
            }

            y += rowHeight;
        }

        string remainingText = Loc.Format("CharacterCreation_PointsRemaining", RemainingPoints(), budget);
        DrawCenteredPlaque(
            ctx, remainingText, PanelBottom - 54, 0.66f,
            RemainingPoints() == 0 ? GothicUi.LogHeal : GothicUi.GoldMid);
    }

    private void DrawPortraitStep(UiRenderContext ctx)
    {
        TownChrome.DrawCardPanel(ctx.Batch, ctx.Pixel, _cardArt, _portraitMenu.Bounds);
        _portraitMenu.Draw(ctx);

        SpriteFont font = ctx.Font;
        Rectangle card = _portraitPreviewBounds;
        Texture2D? backdrop = _cardArt.BackdropFor(_classId);
        if (backdrop is not null)
        {
            DrawCovered(ctx, backdrop, card);
            ctx.Batch.Draw(ctx.Pixel, card, new Color(8, 10, 14) * 0.34f);
        }
        else
        {
            Color accent = HeroCardArt.FallbackBackdropColor(_classId);
            GothicUi.DrawVerticalGradient(
                ctx.Batch, ctx.Pixel, card,
                Color.Lerp(new Color(32, 30, 38), accent, 0.35f), new Color(12, 12, 16));
        }

        string? selectedPath = _portraitMenu.SelectedIndex >= 0 && _portraitMenu.SelectedIndex < _portraitOptions.Count
            ? _portraitOptions[_portraitMenu.SelectedIndex]
            : _selectedPortrait;
        Texture2D? art = selectedPath is not null
            ? _portraitTextures.GetValueOrDefault(selectedPath)
            : null;

        Rectangle artRect = new(card.X + 4, card.Y + 4, card.Width - 8, card.Height - 8);
        if (art is not null)
        {
            DrawCovered(ctx, art, artRect, verticalAnchor: 0f);
        }
        else
        {
            ctx.Batch.Draw(ctx.Pixel, artRect, new Color(20, 24, 32));
            string initial = string.IsNullOrWhiteSpace(_name)
                ? Loc.Get("CharacterCreation_NameInitialPlaceholder")
                : _name.Trim()[..1].ToUpperInvariant();
            const float initScale = 2.4f;
            Vector2 size = font.MeasureString(initial) * initScale;
            ctx.Batch.DrawString(
                font, initial,
                new Vector2(artRect.X + (artRect.Width - size.X) / 2f, artRect.Y + (artRect.Height - size.Y) / 2f),
                GothicUi.GoldMid * 0.75f, 0f, Vector2.Zero, initScale, SpriteEffects.None, 0f);
        }

        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, card, FrameCornerPortrait);

        string caption = selectedPath is not null
            ? Path.GetFileNameWithoutExtension(selectedPath)
            : Loc.Get("CharacterCreation_NoPortraitCaption");
        // Plaque centred on the preview card (the card itself is card-bordered).
        float captionWidth = font.MeasureString(caption).X * 0.64f;
        int captionPadX = 12;
        int captionPadY = 3;
        int captionWidthPx = (int)Math.Ceiling(captionWidth) + 2 * captionPadX;
        int captionHeightPx = (int)Math.Ceiling(font.LineSpacing * 0.64f) + 2 * captionPadY;
        int captionX = Math.Clamp(
            card.X + (card.Width - captionWidthPx) / 2, card.X, Math.Max(card.X, card.Right - captionWidthPx));
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(captionX, card.Bottom + 8 - captionPadY, captionWidthPx, captionHeightPx),
            UiKit.CeilingBandColor, UiKit.BorderColor);
        ctx.Batch.DrawString(
            font, caption,
            new Vector2(card.X + (card.Width - captionWidth) / 2f, card.Bottom + 8),
            GothicUi.MutedText, 0f, Vector2.Zero, 0.64f, SpriteEffects.None, 0f);
    }

    // Fitted bordered plaque behind one centred line, preserving the
    // line's original centred x and top y. UiKit.DrawBox gives the fill +
    // border; padding keeps the text clear of the border.
    private static void DrawCenteredPlaque(
        UiRenderContext ctx, string text, float y, float scale, Color color, int padX = 12, int padY = 3)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        SpriteFont font = ctx.Font;
        float w = font.MeasureString(text).X * scale;
        int panelWidth = (int)Math.Ceiling(w) + 2 * padX;
        int panelHeight = (int)Math.Ceiling(font.LineSpacing * scale) + 2 * padY;
        int panelX = Math.Clamp(
            (int)Math.Floor((VirtualScreen.Width - w) / 2f) - padX, 0, Math.Max(0, VirtualScreen.Width - panelWidth));
        int panelY = Math.Clamp((int)Math.Round(y) - padY, 0, Math.Max(0, VirtualScreen.Height - panelHeight));
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel, new Rectangle(panelX, panelY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
        ctx.Batch.DrawString(
            font, text, new Vector2((VirtualScreen.Width - w) / 2f, y),
            color, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
    }

    // Bordered panel behind the footer key-hint line (DrawKeyHint draws
    // shadowed text only, centred at VirtualScreen.Height - 22, HintScale).
    private void DrawHintPanel(UiRenderContext ctx)
    {
        if (string.IsNullOrEmpty(_hint.Text))
        {
            return;
        }

        const int hintY = VirtualScreen.Height - 22;
        const int padX = 10;
        const int padY = 2;
        float textWidth = ctx.Font.MeasureString(_hint.Text).X * HintScale;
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

    private CharacterAttributes BaselineAttributes()
    {
        if (_classId.Length == 0 || _raceId.Length == 0)
        {
            return new CharacterAttributes(0, 0, 0, 0, 0, 0);
        }

        try
        {
            ClassDef cls = ClassTree.ById(_classId);
            ClassGrowth race = Progression.RaceModifiers(_raceId);
            return new CharacterAttributes(
                cls.Base.Str + race.Str,
                cls.Base.Vit + race.Vit,
                cls.Base.Int + race.Int,
                cls.Base.Wis + race.Wis,
                cls.Base.Agi + race.Agi,
                cls.Base.Luc + race.Luc);
        }
        catch (Exception ex) when (ex is ArgumentException or KeyNotFoundException)
        {
            return new CharacterAttributes(0, 0, 0, 0, 0, 0);
        }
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
}
