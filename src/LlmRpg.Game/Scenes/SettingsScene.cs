using LlmRpg.Core.Settings;
using LlmRpg.Core.Story;
using LlmRpg.Game.Localization;
using LlmRpg.Game.Ui;
using LlmRpg.Inference;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace LlmRpg.Game.Scenes;

/// <summary>
/// The title-level Settings screen: screen resolution, language and the
/// inference backend/GPU pickers, with explicit Save and Cancel buttons.
/// The resolution and language options are persisted to
/// <c>&lt;save-root&gt;/settings.json</c> on Save and reloaded at startup;
/// Save also resizes the window/backbuffer to the selected resolution
/// immediately. Cancel (and Esc) discards the draft picks without changing
/// the active settings or the window size.
/// </summary>
/// <remarks>
/// <para>
/// The draft picks live in scene-local fields seeded from the host's loaded
/// <see cref="GameSettings"/>; nothing is applied until Save. The layout
/// uses the shared town chrome (backdrop + outer card frame + card-bordered
/// main panel, matching the title/character-creation screens) and the
/// standard M2 bordered option boxes around every label/value row and button.
/// </para>
/// <para>
/// Input is keyboard-only like the other town scenes: Up/Down select a row
/// (wrapping), Left/Right cycle the selected option (or move between the
/// Save/Cancel buttons), Enter cycles an option or activates the selected
/// button, Esc cancels. The scene seeds its edge bookkeeping from the live
/// keyboard state at construction so the activating Enter cannot leak into
/// the first fed frame.
/// </para>
/// </remarks>
public sealed class SettingsScene : ITownScene
{
    // ═══ Tunable constants (ONE block per file) ═══

    // Virtual canvas is 1024×576 (VirtualScreen.Width/Height).

    // Screen chrome (CharacterCreationScene / TitleScene language).
    private const int Margin = 16;
    private const int PlaqueY = 10;
    private const int PlaqueWidth = 320;
    private const int PlaqueHeight = 36;
    private const int PlaqueCorner = 14;
    private const float TitleScale = 0.86f;
    private static string TitleText => Loc.Get("Settings_Title");

    // Main card panel.
    private const int PanelX = 112;
    private const int PanelY = 86;
    private const int PanelWidth = 800;
    private const int PanelHeight = 438;
    private const int PanelCorner = 24;
    private const int ContentX = PanelX + 28;
    private const int ContentWidth = PanelWidth - 56;
    private const int RowHeight = 36;

    // Option rows + section headers.
    private const int DisplayHeaderY = 100;
    private const int ResolutionRowY = 120;
    private const int LanguageRowY = 162;
    private const int InferenceHeaderY = 208;
    private const int BackendRowY = 228;
    private const int GpuRowY = 270;
    private const float SectionScale = 0.68f;

    // Read-only resolved-config box.
    private const int ConfigBoxY = 316;
    private const int ConfigBoxHeight = 102;
    private const float ConfigScale = 0.64f;
    private const int ConfigLabelColumn = 74;

    // Save / Cancel buttons.
    private const int ButtonY = 448;
    private const int ButtonWidth = 200;
    private const int ButtonHeight = 38;
    private const int ButtonGap = 24;
    private const int SaveButtonX = PanelX + ((PanelWidth - (2 * ButtonWidth + ButtonGap)) / 2);
    private const int CancelButtonX = SaveButtonX + ButtonWidth + ButtonGap;

    // Toast + hint.
    private const int ToastY = 522;
    private const int ToastHeight = 22;
    private const int HintY = VirtualScreen.Height - 22;
    private const float HintScale = 0.62f;

    private static string SaveLabel => Loc.Get("Settings_SaveButton");
    private static string CancelLabel => Loc.Get("Settings_CancelButton");
    private static string HintText => Loc.Get("Settings_Hint");

    // Row indices.
    private const int RowResolution = 0;
    private const int RowLanguage = 1;
    private const int RowBackend = 2;
    private const int RowGpu = 3;
    private const int RowSave = 4;
    private const int RowCancel = 5;
    private const int RowCount = 6;
    private const int OptionRowCount = 4;

    // Copy.
    private static string DisplaySection => Loc.Get("Settings_DisplaySection");
    private static string InferenceSection => Loc.Get("Settings_InferenceSection");
    private static string ResolutionLabel => Loc.Get("Settings_ResolutionLabel");
    private static string LanguageLabel => Loc.Get("Settings_LanguageLabel");
    private static string BackendLabelText => Loc.Get("Settings_BackendLabel");
    private static string GpuLabelText => Loc.Get("Settings_GpuLabel");
    private static string ConfigTitle => Loc.Get("Settings_ConfigTitle");
    private static string ModelLabel => Loc.Get("Settings_ModelLabel");
    private static string NativeLabel => Loc.Get("Settings_NativeLabel");
    private static string SidecarLabel => Loc.Get("Settings_SidecarLabel");
    private static string VulkanLabel => Loc.Get("Settings_VulkanLabel");
    private static string ThreadsLabel => Loc.Get("Settings_ThreadsLabel");
    private static string NotFound => Loc.Get("Settings_NotFound");
    private static string VulkanDefault => Loc.Get("Settings_VulkanDefault");

    // The GPU step control (unchanged from the inference settings screen).
    private const int GpuCpuOnly = 0;
    private const int GpuAllLayers = 99;

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;
    private readonly RaonOptions _resolved;

    // Draft picks (only applied on Save).
    private int _resolutionIndex;
    private int _languageIndex;
    private RaonBackendMode _backendPick;
    private int _gpuPick;
    private int _selectedRow;

    private readonly ToastStack _toasts;

    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    private KeyboardState _previousKeyboard = new();

    /// <summary>Always false — Esc/save pop back to the title; the scene never exits the game.</summary>
    public bool ExitRequested => false;

    /// <param name="host">The town host (settings, save root, assets, scene stack).</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public SettingsScene(TownGame host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;

        GameSettings settings = host.Settings;
        _resolutionIndex = settings.ResolutionIndex;
        _languageIndex = IndexOfLanguage(settings.Language);
        _resolved = RaonRuntimeConfig.Build(host.Roster is not null);
        _backendPick = host.BackendOverride ?? _resolved.BackendMode;
        _gpuPick = host.GpuOverride ?? _resolved.GpuLayerCount;

        _toasts = new ToastStack(
            new Rectangle(Margin, ToastY, VirtualScreen.Width - 2 * Margin, ToastHeight), maxMessages: 1);

        // Seed edge detection from the live keyboard so the activating Enter
        // held on entry cannot phantom-activate the first row.
        _previousKeyboard = Keyboard.GetState();
    }

    /// <summary>Loads the shared backdrop + card-border art and the 1×1 white pixel texture.</summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });
        _backdrop = TownChrome.LoadBackdrop(_host.Assets, TownChrome.TitleBackdropPath);
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>One frame of input — no file IO except the explicit Save action (host handles it).</summary>
    public void Update(KeyboardState keyboard)
    {
        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Up))
        {
            MoveSelection(-1);
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Down))
        {
            MoveSelection(1);
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Left))
        {
            MoveHorizontal(-1);
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
        {
            MoveHorizontal(1);
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter))
        {
            ActivateSelected();
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
        {
            _host.PopScene(); // cancel — discard draft picks
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>One frame of rendering — backdrop + outer frame + panel + bordered rows/buttons.</summary>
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
        DrawTitlePlaque(ctx);

        var panelBounds = new Rectangle(PanelX, PanelY, PanelWidth, PanelHeight);
        TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, panelBounds, inflate: 0, corner: PanelCorner);

        DrawSectionHeader(ctx, DisplaySection, DisplayHeaderY);
        DrawOptionRow(ctx, RowResolution, ResolutionRowY, ResolutionLabel, CurrentResolution().Label);
        DrawOptionRow(ctx, RowLanguage, LanguageRowY, LanguageLabel, Loc.LanguageName(CurrentLanguage().Id));

        DrawSectionHeader(ctx, InferenceSection, InferenceHeaderY);
        DrawOptionRow(ctx, RowBackend, BackendRowY, BackendLabelText, BackendLabel(_backendPick));
        DrawOptionRow(ctx, RowGpu, GpuRowY, GpuLabelText, GpuLabel(_gpuPick));

        DrawResolvedConfig(ctx);
        DrawButton(ctx, new Rectangle(SaveButtonX, ButtonY, ButtonWidth, ButtonHeight), SaveLabel, _selectedRow == RowSave);
        DrawButton(ctx, new Rectangle(CancelButtonX, ButtonY, ButtonWidth, ButtonHeight), CancelLabel, _selectedRow == RowCancel);

        if (_toasts.Count > 0)
        {
            batch.Draw(ctx.Pixel, _toasts.Bounds, new Color(8, 10, 14) * 0.42f);
            _toasts.Draw(ctx);
        }

        GothicUi.DrawKeyHint(batch, font, HintText, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), HintY, HintScale);
        batch.End();
    }

    private void DrawTitlePlaque(UiRenderContext ctx)
    {
        var plaque = new Rectangle((VirtualScreen.Width - PlaqueWidth) / 2, PlaqueY, PlaqueWidth, PlaqueHeight);
        ctx.Batch.Draw(ctx.Pixel, plaque, new Color(10, 13, 19) * 0.96f);
        GothicUi.DrawCardBorder(ctx.Batch, ctx.Pixel, _cardArt, plaque, PlaqueCorner);
        float w = ctx.Font.MeasureString(TitleText).X * TitleScale;
        Vector2 pos = new(
            plaque.X + ((plaque.Width - w) / 2f),
            plaque.Y + ((plaque.Height - (ctx.Font.LineSpacing * TitleScale)) / 2f));
        ctx.Batch.DrawString(ctx.Font, TitleText, pos + new Vector2(1, 1), Color.Black * 0.75f, 0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
        ctx.Batch.DrawString(ctx.Font, TitleText, pos, GothicUi.GoldBright, 0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
    }

    private static void DrawSectionHeader(UiRenderContext ctx, string text, int y)
    {
        ctx.Batch.DrawString(
            ctx.Font, text, new Vector2(ContentX + 4, y), GothicUi.GoldMid,
            0f, Vector2.Zero, SectionScale, SpriteEffects.None, 0f);
    }

    /// <summary>One option row: the standard bordered box with label + right-aligned value.</summary>
    private void DrawOptionRow(UiRenderContext ctx, int rowIndex, int y, string label, string detail)
    {
        var row = new Rectangle(ContentX, y, ContentWidth, RowHeight);
        bool selected = _selectedRow == rowIndex;
        Color fill = selected ? UiKit.FloorBandColor : UiKit.CeilingBandColor;
        Color border = selected ? UiKit.SelectionTextColor : UiKit.BorderColor;
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, row, fill, border);

        float textY = row.Y + ((row.Height - ctx.Font.LineSpacing) / 2f);
        Color labelColor = selected ? UiKit.SelectionTextColor : UiKit.RowTextColor;
        Color detailColor = selected ? UiKit.SelectionTextColor : UiKit.DetailTextColor;
        ctx.Batch.DrawString(ctx.Font, label, new Vector2(row.X + 12, textY), labelColor);

        float detailX = row.Right - 12 - ctx.Font.MeasureString(detail).X;
        ctx.Batch.DrawString(ctx.Font, detail, new Vector2(detailX, textY), detailColor);
    }

    private void DrawResolvedConfig(UiRenderContext ctx)
    {
        var box = new Rectangle(ContentX, ConfigBoxY, ContentWidth, ConfigBoxHeight);
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, box, new Color(26, 23, 21), UiKit.BorderColor);

        float textX = box.X + 12;
        ctx.Batch.DrawString(
            ctx.Font, ConfigTitle, new Vector2(textX, box.Y + 8), GothicUi.GoldMid,
            0f, Vector2.Zero, ConfigScale, SpriteEffects.None, 0f);

        float lineHeight = (ctx.Font.LineSpacing * ConfigScale) + 1f;
        float valueX = textX + ConfigLabelColumn;
        float maxValueWidth = (box.Right - 12 - valueX) / ConfigScale;
        float y = box.Y + 26;

        DrawConfigLine(ctx, ModelLabel, _resolved.ModelPath, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, NativeLabel, _resolved.NativeLibraryPath ?? NotFound, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, SidecarLabel, _resolved.SidecarServerPath ?? NotFound, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, VulkanLabel, _resolved.VulkanDeviceName ?? VulkanDefault, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, ThreadsLabel, _resolved.Threads.ToString(), textX, valueX, maxValueWidth, ref y, lineHeight);
    }

    private static void DrawConfigLine(
        UiRenderContext ctx, string label, string value,
        float labelX, float valueX, float maxValueWidth,
        ref float y, float lineHeight)
    {
        ctx.Batch.DrawString(
            ctx.Font, label, new Vector2(labelX, y), UiKit.DetailTextColor,
            0f, Vector2.Zero, ConfigScale, SpriteEffects.None, 0f);
        string fitted = UiKit.Ellipsize(ctx.Font, value, maxValueWidth);
        ctx.Batch.DrawString(
            ctx.Font, fitted, new Vector2(valueX, y), UiKit.RowTextColor,
            0f, Vector2.Zero, ConfigScale, SpriteEffects.None, 0f);
        y += lineHeight;
    }

    private static void DrawButton(UiRenderContext ctx, Rectangle bounds, string label, bool selected)
    {
        Color fill = selected ? UiKit.FloorBandColor : UiKit.CeilingBandColor;
        Color border = selected ? UiKit.SelectionTextColor : UiKit.BorderColor;
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, bounds, fill, border);

        float w = ctx.Font.MeasureString(label).X;
        Vector2 pos = new(
            bounds.X + ((bounds.Width - w) / 2f),
            bounds.Y + ((bounds.Height - ctx.Font.LineSpacing) / 2f));
        ctx.Batch.DrawString(ctx.Font, label, pos, selected ? UiKit.SelectionTextColor : UiKit.PrimaryTextColor);
    }

    private void MoveSelection(int direction)
    {
        _selectedRow = (_selectedRow + direction + RowCount) % RowCount;
    }

    private void MoveHorizontal(int direction)
    {
        if (_selectedRow == RowSave)
        {
            if (direction > 0)
            {
                _selectedRow = RowCancel;
            }

            return;
        }

        if (_selectedRow == RowCancel)
        {
            if (direction < 0)
            {
                _selectedRow = RowSave;
            }

            return;
        }

        ChangeOption(_selectedRow, direction);
    }

    private void ActivateSelected()
    {
        if (_selectedRow < OptionRowCount)
        {
            ChangeOption(_selectedRow, 1);
            return;
        }

        if (_selectedRow == RowSave)
        {
            TrySave();
            return;
        }

        _host.PopScene(); // Cancel
    }

    private void ChangeOption(int row, int direction)
    {
        switch (row)
        {
            case RowResolution:
                int resolutionCount = GameSettings.Resolutions.Count;
                _resolutionIndex = (_resolutionIndex + direction + resolutionCount) % resolutionCount;
                break;

            case RowLanguage:
                int languageCount = CampaignLanguages.All.Count;
                _languageIndex = (_languageIndex + direction + languageCount) % languageCount;
                break;

            case RowBackend:
                _backendPick = direction >= 0 ? NextBackendMode(_backendPick) : PreviousBackendMode(_backendPick);
                break;

            case RowGpu:
                _gpuPick = _gpuPick == GpuCpuOnly ? GpuAllLayers : GpuCpuOnly;
                break;
        }
    }

    private void TrySave()
    {
        ResolutionOption resolution = CurrentResolution();
        // Explicit draft object (init-only properties — all three set here).
        var draft = new GameSettings
        {
            ResolutionWidth = resolution.Width,
            ResolutionHeight = resolution.Height,
            Language = CurrentLanguage().Id,
        };

        if (_host.TrySaveSettings(draft, _backendPick, _gpuPick, out string? error))
        {
            _host.PopScene();
            return;
        }

        _toasts.Add(error is null ? Loc.Get("Settings_SaveFailed") : Loc.Format("Settings_SaveFailedWithError", error));
    }

    private ResolutionOption CurrentResolution() => GameSettings.Resolutions[_resolutionIndex];

    private CampaignLanguage CurrentLanguage() => CampaignLanguages.All[_languageIndex];

    private static int IndexOfLanguage(string? languageId)
    {
        string normalized = CampaignLanguages.Normalize(languageId);
        for (int i = 0; i < CampaignLanguages.All.Count; i++)
        {
            if (string.Equals(CampaignLanguages.All[i].Id, normalized, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    private static RaonBackendMode NextBackendMode(RaonBackendMode mode) => mode switch
    {
        RaonBackendMode.Auto => RaonBackendMode.InProcessOnly,
        RaonBackendMode.InProcessOnly => RaonBackendMode.SidecarOnly,
        RaonBackendMode.SidecarOnly => RaonBackendMode.CannedOnly,
        _ => RaonBackendMode.Auto,
    };

    private static RaonBackendMode PreviousBackendMode(RaonBackendMode mode) => mode switch
    {
        RaonBackendMode.Auto => RaonBackendMode.CannedOnly,
        RaonBackendMode.InProcessOnly => RaonBackendMode.Auto,
        RaonBackendMode.SidecarOnly => RaonBackendMode.InProcessOnly,
        _ => RaonBackendMode.SidecarOnly,
    };

    private static string BackendLabel(RaonBackendMode mode) => mode.ToString();

    private static string GpuLabel(int layers) => layers switch
    {
        GpuCpuOnly => Loc.Get("Settings_GpuCpuOnly"),
        GpuAllLayers => Loc.Get("Settings_GpuAllLayers"),
        _ => layers.ToString(),
    };
}
