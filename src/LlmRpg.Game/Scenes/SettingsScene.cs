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
/// Title-level Settings, in two keyboard-navigable tabs: Video
/// (resolution + UI language) and Inference (inference type, backend,
/// campaign model, GPU layers and GPU device). Tab / Shift+Tab switch
/// tabs; Up/Down move within the active tab; Left/Right change the
/// selected option; Enter confirms/cycles; Esc cancels. Picks are
/// drafts only — Save persists and resizes immediately; Cancel (and
/// Esc) discards them. The inference type takes effect on the next
/// engine start / process restart (the native library is chosen once
/// per process), never by hot-swapping.
/// </summary>
public sealed class SettingsScene : ITownScene
{
    private const int Margin = 16;
    private const int PlaqueY = 10;
    private const int PlaqueWidth = 320;
    private const int PlaqueHeight = 36;
    private const int PlaqueCorner = 14;
    private const float TitleScale = 0.86f;
    private static string TitleText => Loc.Get("Settings_Title");

    private const int TabY = 52;
    private const int TabPadX = 6;
    private const int TabSpacing = 24;

    private const int PanelX = 112;
    private const int PanelY = 86;
    private const int PanelWidth = 800;
    private const int PanelHeight = 438;
    private const int PanelCorner = 24;
    private const int ContentX = PanelX + 28;
    private const int ContentWidth = PanelWidth - 56;
    private const int RowHeight = 36;

    // Video tab rows.
    private const int VideoResolutionRowY = 112;
    private const int VideoLanguageRowY = 154;

    // Inference tab rows.
    private const int InferenceTypeRowY = 112;
    private const int BackendRowY = 154;
    private const int ModelRowY = 196;
    private const int GpuLayersRowY = 238;
    private const int GpuDeviceRowY = 280;

    private const int ConfigBoxY = 322;
    private const int ConfigBoxHeight = 102;
    private const float ConfigScale = 0.64f;
    private const int ConfigLabelColumn = 74;

    private const int InferenceHintY = ConfigBoxY + ConfigBoxHeight + 6;
    private const float InferenceHintScale = 0.62f;

    private const int ButtonY = 460;
    private const int ButtonWidth = 200;
    private const int ButtonHeight = 38;
    private const int ButtonGap = 24;
    private const int SaveButtonX = PanelX + ((PanelWidth - (2 * ButtonWidth + ButtonGap)) / 2);
    private const int CancelButtonX = SaveButtonX + ButtonWidth + ButtonGap;

    private const int ToastY = 522;
    private const int ToastHeight = 22;
    private const int HintY = VirtualScreen.Height - 22;
    private const float HintScale = 0.62f;

    private static string SaveLabel => Loc.Get("Settings_SaveButton");
    private static string CancelLabel => Loc.Get("Settings_CancelButton");
    private static string HintText => Loc.Get("Settings_Hint");

    private enum SettingsTab
    {
        Video,
        Inference,
    }

    private static readonly SettingsTab[] Tabs = [SettingsTab.Video, SettingsTab.Inference];

    // Row indices, per tab (Save/Cancel are always the last two rows).
    private const int VideoRowResolution = 0;
    private const int VideoRowLanguage = 1;

    private const int InferenceRowType = 0;
    private const int InferenceRowBackend = 1;
    private const int InferenceRowModel = 2;
    private const int InferenceRowGpuLayers = 3;
    private const int InferenceRowGpuDevice = 4;

    private static string VideoTabLabel => Loc.Get("Settings_VideoTab");
    private static string InferenceTabLabel => Loc.Get("Settings_InferenceTab");
    private static string ResolutionLabel => Loc.Get("Settings_ResolutionLabel");
    private static string LanguageLabel => Loc.Get("Settings_LanguageLabel");
    private static string InferenceTypeLabel => Loc.Get("Settings_InferenceTypeLabel");
    private static string BackendLabelText => Loc.Get("Settings_BackendLabel");
    private static string ModelFileLabel => Loc.Get("Settings_ModelFileLabel");
    private static string NoModels => Loc.Get("Settings_NoModels");
    private static string GpuLayersLabelText => Loc.Get("Settings_GpuLabel");
    private static string GpuDeviceLabelText => Loc.Get("Settings_GpuDeviceLabel");
    private static string ConfigTitle => Loc.Get("Settings_ConfigTitle");
    private static string ModelLabel => Loc.Get("Settings_ModelLabel");
    private static string NativeLabel => Loc.Get("Settings_NativeLabel");
    private static string SidecarLabel => Loc.Get("Settings_SidecarLabel");
    private static string VulkanLabel => Loc.Get("Settings_VulkanLabel");
    private static string ThreadsLabel => Loc.Get("Settings_ThreadsLabel");
    private static string NotFound => Loc.Get("Settings_NotFound");
    private static string NotApplicable => Loc.Get("Settings_NotApplicable");
    private static string VulkanDefault => Loc.Get("Settings_VulkanDefault");
    private static string InferenceHint => Loc.Get("Settings_InferenceTypeHint");

    private const int GpuCpuOnly = GameSettings.GpuCpuOnly;
    private const int GpuAllLayers = GameSettings.GpuAllLayers;

    /// <summary>
    /// One GPU-device picker entry: Auto (all layers, the backend picks
    /// the device) or a specific enumerated Vulkan device (all layers
    /// on that device). <see cref="Device"/> is null for Auto.
    /// </summary>
    private sealed record GpuDeviceOption(string? Device, string Label);

    private static readonly Color BackgroundColor = new(24, 22, 20);

    private readonly TownGame _host;
    private readonly RaonOptions _resolved;
    private readonly string _modelsDirectory;
    private readonly IReadOnlyList<string> _modelFiles;

    // Draft picks (only applied on Save).
    private int _tabIndex;
    private int _resolutionIndex;
    private int _languageIndex;
    private int _modelIndex;
    private InferenceType _inferenceTypePick;
    private RaonBackendMode _backendPick;
    private int _gpuLayersPick;
    private readonly List<GpuDeviceOption> _gpuDeviceOptions;
    private int _gpuDeviceIndex;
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
        _inferenceTypePick = settings.InferenceType;
        _modelsDirectory = ModelCatalog.ModelsDirectory(host.Repository.Root);
        _modelFiles = ModelCatalog.ListGgufFiles(_modelsDirectory);
        string? selectedModel = ModelCatalog.DefaultSelection(_modelFiles, settings.ModelFile);
        _modelIndex = selectedModel is null ? 0 : IndexOfModel(selectedModel);
        // Persisted GPU picks are the fallback under env vars, so the
        // resolved config shows what inference would actually use.
        _resolved = RaonRuntimeConfig.Build(
            host.Roster is not null,
            selectedVulkanDevice: settings.VulkanDevice,
            selectedGpuLayers: settings.GpuLayers,
            inferenceTypeOverride: host.InferenceTypeOverride,
            selectedInferenceType: settings.InferenceType);
        _backendPick = host.BackendOverride ?? _resolved.BackendMode;
        int effectiveLayers = host.GpuOverride ?? _resolved.GpuLayerCount;
        string? effectiveDevice = host.GpuOverride is not null
            ? host.VulkanDeviceOverride
            : _resolved.VulkanDeviceName;
        _gpuLayersPick = effectiveLayers <= 0 ? GpuCpuOnly : GpuAllLayers;
        _gpuDeviceOptions = BuildGpuDeviceOptions(effectiveDevice);
        _gpuDeviceIndex = IndexOfGpuDeviceOption(effectiveLayers, effectiveDevice);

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
            ChangeSelectedOption(-1);
        }
        else if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Right))
        {
            ChangeSelectedOption(1);
        }

        if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Tab))
        {
            bool shift = keyboard.IsKeyDown(Keys.LeftShift) || keyboard.IsKeyDown(Keys.RightShift);
            MoveTab(shift ? -1 : 1);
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

    /// <summary>One frame of rendering — backdrop + outer frame + panel + tab strip + rows/buttons.</summary>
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
        DrawTabs(ctx);

        var panelBounds = new Rectangle(PanelX, PanelY, PanelWidth, PanelHeight);
        TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, panelBounds, inflate: 0, corner: PanelCorner);

        if (_tab == SettingsTab.Video)
        {
            DrawOptionRow(ctx, VideoRowResolution, VideoResolutionRowY, ResolutionLabel, CurrentResolution().Label);
            DrawOptionRow(ctx, VideoRowLanguage, VideoLanguageRowY, LanguageLabel, Loc.LanguageName(CurrentLanguage().Id));
        }
        else
        {
            DrawOptionRow(ctx, InferenceRowType, InferenceTypeRowY, InferenceTypeLabel, InferenceTypes.DisplayName(_inferenceTypePick));
            DrawOptionRow(ctx, InferenceRowBackend, BackendRowY, BackendLabelText, BackendLabel(_backendPick));
            DrawOptionRow(ctx, InferenceRowModel, ModelRowY, ModelFileLabel, CurrentModelLabel());
            DrawOptionRow(
                ctx, InferenceRowGpuLayers, GpuLayersRowY, GpuLayersLabelText, GpuLayersLabel(),
                IsRowEnabled(InferenceRowGpuLayers));
            DrawOptionRow(
                ctx, InferenceRowGpuDevice, GpuDeviceRowY, GpuDeviceLabelText, CurrentGpuDeviceOption().Label,
                IsRowEnabled(InferenceRowGpuDevice));

            DrawResolvedConfig(ctx);
            DrawInferenceHint(ctx);
        }

        DrawButton(ctx, new Rectangle(SaveButtonX, ButtonY, ButtonWidth, ButtonHeight), SaveLabel, _selectedRow == SaveRow);
        DrawButton(ctx, new Rectangle(CancelButtonX, ButtonY, ButtonWidth, ButtonHeight), CancelLabel, _selectedRow == CancelRow);

        if (_toasts.Count > 0)
        {
            // ToastStack draws text only; back it with a bordered box.
            UiKit.DrawBox(ctx.Batch, ctx.Pixel, _toasts.Bounds, new Color(8, 10, 14) * 0.42f, UiKit.BorderColor);
            _toasts.Draw(ctx);
        }

        DrawHintPanel(ctx);
        GothicUi.DrawKeyHint(batch, font, HintText, new Rectangle(0, 0, VirtualScreen.Width, VirtualScreen.Height), HintY, HintScale);
        batch.End();
    }

    private SettingsTab _tab => Tabs[_tabIndex];

    private int SaveRow => RowCount(_tab) - 2;

    private int CancelRow => RowCount(_tab) - 1;

    private static int RowCount(SettingsTab tab) => tab switch
    {
        SettingsTab.Video => 4,
        _ => 7,
    };

    private bool IsOptionRow(int row) => row < RowCount(_tab) - 2;

    private static string TabName(SettingsTab tab) => tab switch
    {
        SettingsTab.Video => VideoTabLabel,
        _ => InferenceTabLabel,
    };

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

    /// <summary>Tab strip above the panel: active tab floor-band + gold, others ceiling-band.</summary>
    private void DrawTabs(UiRenderContext ctx)
    {
        float x = PanelX;
        for (int i = 0; i < Tabs.Length; i++)
        {
            string name = TabName(Tabs[i]);
            float width = ctx.Font.MeasureString(name).X;
            bool active = i == _tabIndex;
            UiKit.DrawBox(
                ctx.Batch, ctx.Pixel,
                new Rectangle((int)(x - TabPadX), TabY - 2, (int)width + 2 * TabPadX, ctx.Font.LineSpacing + 4),
                active ? UiKit.FloorBandColor : UiKit.CeilingBandColor, UiKit.BorderColor);
            ctx.Batch.DrawString(ctx.Font, name, new Vector2(x, TabY), active ? UiKit.SelectionTextColor : UiKit.RowTextColor);
            x += width + TabSpacing;
        }
    }

    /// <summary>
    /// Bordered panel behind the footer key-hint line. DrawKeyHint draws
    /// shadowed text only (centered at <see cref="HintY"/> at
    /// <see cref="HintScale"/>); this panel is fitted to that measured text
    /// with padding, preserving the hint's position. Drawn before the hint
    /// so the text sits on top.
    /// </summary>
    private void DrawHintPanel(UiRenderContext ctx)
    {
        string text = HintText;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        const int padX = 10;
        const int padY = 2;
        float textWidth = ctx.Font.MeasureString(text).X * HintScale;
        int panelWidth = (int)Math.Ceiling(textWidth) + 2 * padX;
        if (panelWidth > VirtualScreen.Width)
        {
            panelWidth = VirtualScreen.Width;
        }

        int panelHeight = (int)Math.Ceiling(ctx.Font.LineSpacing * HintScale) + 2 * padY;
        int panelX = Math.Clamp((int)Math.Floor((VirtualScreen.Width - textWidth) / 2f) - padX, 0, VirtualScreen.Width - panelWidth);
        int panelY = Math.Clamp(HintY - padY, 0, Math.Max(0, VirtualScreen.Height - panelHeight));
        UiKit.DrawBox(
            ctx.Batch, ctx.Pixel,
            new Rectangle(panelX, panelY, panelWidth, panelHeight),
            UiKit.CeilingBandColor, UiKit.BorderColor);
    }

    /// <summary>One option row: the standard bordered box with label + right-aligned value. Dim rows render SlateGray and are not selectable.</summary>
    private void DrawOptionRow(UiRenderContext ctx, int rowIndex, int y, string label, string detail, bool enabled = true)
    {
        var row = new Rectangle(ContentX, y, ContentWidth, RowHeight);
        bool selected = enabled && _selectedRow == rowIndex;
        Color fill = selected ? UiKit.FloorBandColor : UiKit.CeilingBandColor;
        Color border = selected ? UiKit.SelectionTextColor : enabled ? UiKit.BorderColor : UiKit.DimBorderColor;
        UiKit.DrawBox(ctx.Batch, ctx.Pixel, row, fill, border);

        float textY = row.Y + ((row.Height - ctx.Font.LineSpacing) / 2f);
        Color labelColor = selected ? UiKit.SelectionTextColor : enabled ? UiKit.RowTextColor : UiKit.DimTextColor;
        Color detailColor = selected ? UiKit.SelectionTextColor : enabled ? UiKit.DetailTextColor : UiKit.DimTextColor;
        ctx.Batch.DrawString(ctx.Font, label, new Vector2(row.X + 12, textY), labelColor);

        float maxDetailWidth = row.Width - 36 - ctx.Font.MeasureString(label).X;
        string fittedDetail = UiKit.Ellipsize(ctx.Font, detail, maxDetailWidth);
        float detailX = row.Right - 12 - ctx.Font.MeasureString(fittedDetail).X;
        ctx.Batch.DrawString(ctx.Font, fittedDetail, new Vector2(detailX, textY), detailColor);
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

        string modelPath = RaonRuntimeConfig.ResolveModelPath(_modelsDirectory, CurrentModelFile());
        DrawConfigLine(ctx, ModelLabel, modelPath, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, NativeLabel, _resolved.NativeLibraryPath ?? NotFound, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, SidecarLabel, _resolved.SidecarServerPath ?? NotFound, textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, VulkanLabel, DraftVulkanConfigLabel(), textX, valueX, maxValueWidth, ref y, lineHeight);
        DrawConfigLine(ctx, ThreadsLabel, _resolved.Threads.ToString(), textX, valueX, maxValueWidth, ref y, lineHeight);
    }

    private void DrawInferenceHint(UiRenderContext ctx)
    {
        string fitted = UiKit.Ellipsize(ctx.Font, InferenceHint, ContentWidth / InferenceHintScale);
        ctx.Batch.DrawString(
            ctx.Font, fitted, new Vector2(ContentX, InferenceHintY), UiKit.DetailTextColor,
            0f, Vector2.Zero, InferenceHintScale, SpriteEffects.None, 0f);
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

    private void MoveTab(int direction)
    {
        _tabIndex = (_tabIndex + direction + Tabs.Length) % Tabs.Length;
        _selectedRow = FirstEnabledRow();
    }

    private int FirstEnabledRow()
    {
        for (int row = 0; row < RowCount(_tab); row++)
        {
            if (IsRowEnabled(row))
            {
                return row;
            }
        }

        return SaveRow;
    }

    /// <summary>
    /// Relevance gating for the Inference tab: GPU layers only matters
    /// for GPU backends (Vulkan/CUDA); the Vulkan device pin only
    /// matters for Vulkan with all layers. Everything else is always
    /// enabled. Dimmed rows are skipped by navigation and never
    /// activate — their drafts are preserved for when they become
    /// relevant again.
    /// </summary>
    private bool IsRowEnabled(int row)
    {
        if (_tab == SettingsTab.Video || row >= RowCount(_tab) - 2)
        {
            return true;
        }

        return row switch
        {
            InferenceRowGpuLayers => InferenceTypes.IsGpuBackend(_inferenceTypePick),
            InferenceRowGpuDevice => _inferenceTypePick == InferenceType.Vulkan && _gpuLayersPick == GpuAllLayers,
            _ => true,
        };
    }

    private void MoveSelection(int direction)
    {
        int count = RowCount(_tab);
        for (int step = 1; step <= count; step++)
        {
            int candidate = (_selectedRow + direction * step + count) % count;
            if (IsRowEnabled(candidate))
            {
                _selectedRow = candidate;
                return;
            }
        }
    }

    private void ChangeSelectedOption(int direction)
    {
        if (IsOptionRow(_selectedRow) && IsRowEnabled(_selectedRow))
        {
            ChangeOption(_selectedRow, direction);
        }
    }

    private void ActivateSelected()
    {
        if (IsOptionRow(_selectedRow))
        {
            if (IsRowEnabled(_selectedRow))
            {
                ChangeOption(_selectedRow, 1);
            }

            return;
        }

        if (_selectedRow == SaveRow)
        {
            TrySave();
            return;
        }

        _host.PopScene(); // Cancel
    }

    private void ChangeOption(int row, int direction)
    {
        if (_tab == SettingsTab.Video)
        {
            switch (row)
            {
                case VideoRowResolution:
                    int resolutionCount = GameSettings.Resolutions.Count;
                    _resolutionIndex = (_resolutionIndex + direction + resolutionCount) % resolutionCount;
                    break;

                case VideoRowLanguage:
                    int languageCount = CampaignLanguages.All.Count;
                    _languageIndex = (_languageIndex + direction + languageCount) % languageCount;
                    break;
            }

            return;
        }

        switch (row)
        {
            case InferenceRowType:
                int typeCount = InferenceTypes.All.Count;
                int typeIndex = (InferenceTypes.IndexOf(_inferenceTypePick) + direction + typeCount) % typeCount;
                _inferenceTypePick = InferenceTypes.All[typeIndex];
                break;

            case InferenceRowBackend:
                _backendPick = direction >= 0 ? NextBackendMode(_backendPick) : PreviousBackendMode(_backendPick);
                break;

            case InferenceRowModel:
                if (_modelFiles.Count > 0)
                {
                    _modelIndex = (_modelIndex + direction + _modelFiles.Count) % _modelFiles.Count;
                }

                break;

            case InferenceRowGpuLayers:
                // Two options only: CPU-only (0) <-> all layers (99).
                _gpuLayersPick = _gpuLayersPick <= 0 ? GpuAllLayers : GpuCpuOnly;
                break;

            case InferenceRowGpuDevice:
                _gpuDeviceIndex = (_gpuDeviceIndex + direction + _gpuDeviceOptions.Count) % _gpuDeviceOptions.Count;
                break;
        }

        // A change can make the selected row irrelevant (e.g. switching
        // inference type); never leave the selection on a dim row.
        if (!IsRowEnabled(_selectedRow))
        {
            _selectedRow = FirstEnabledRow();
        }
    }

    private void TrySave()
    {
        ResolutionOption resolution = CurrentResolution();
        int gpuLayers = EffectiveGpuLayers();
        string? gpuDevice = _inferenceTypePick == InferenceType.Vulkan && gpuLayers > 0
            ? CurrentGpuDeviceOption().Device
            : null;
        var draft = new GameSettings
        {
            ResolutionWidth = resolution.Width,
            ResolutionHeight = resolution.Height,
            Language = CurrentLanguage().Id,
            InferenceType = _inferenceTypePick,
            ModelFile = CurrentModelFile(),
            GpuLayers = gpuLayers,
            VulkanDevice = gpuDevice,
        };

        if (_host.TrySaveSettings(draft, _backendPick, gpuLayers, gpuDevice, out string? error))
        {
            _host.PopScene();
            return;
        }

        _toasts.Add(error is null ? Loc.Get("Settings_SaveFailed") : Loc.Format("Settings_SaveFailedWithError", error));
    }

    private ResolutionOption CurrentResolution() => GameSettings.Resolutions[_resolutionIndex];

    private CampaignLanguage CurrentLanguage() => CampaignLanguages.All[_languageIndex];

    private string CurrentModelLabel() => _modelFiles.Count == 0 ? NoModels : _modelFiles[_modelIndex];

    private string? CurrentModelFile()
    {
        if (_modelFiles.Count == 0)
        {
            return _host.Settings.ModelFile;
        }

        return _modelFiles[_modelIndex];
    }

    /// <summary>GPU layers actually in force for the draft: CPU inference type forces CPU-only.</summary>
    private int EffectiveGpuLayers() => _inferenceTypePick == InferenceType.Cpu ? GpuCpuOnly : _gpuLayersPick;

    private string GpuLayersLabel() => EffectiveGpuLayers() <= 0
        ? Loc.Get("Settings_GpuCpuOnly")
        : Loc.Get("Settings_GpuAllLayers");

    private int IndexOfModel(string? modelFile)
    {
        for (int i = 0; i < _modelFiles.Count; i++)
        {
            if (string.Equals(_modelFiles[i], modelFile, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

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

    private GpuDeviceOption CurrentGpuDeviceOption() => _gpuDeviceOptions[_gpuDeviceIndex];

    /// <summary>
    /// Auto, then one entry per enumerated Vulkan device (all layers).
    /// A valid <paramref name="effectiveDevice"/> that was not
    /// enumerated (saved pin / env pin on a machine without that GPU)
    /// is kept as a trailing entry so the current pick stays visible
    /// and re-saveable.
    /// </summary>
    private static List<GpuDeviceOption> BuildGpuDeviceOptions(string? effectiveDevice)
    {
        var options = new List<GpuDeviceOption>
        {
            new(null, Loc.Get("Settings_GpuAuto")),
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (VulkanDeviceInfo device in VulkanDeviceDiscovery.Enumerate())
        {
            if (!seen.Add(device.Id))
            {
                continue;
            }

            string label = string.Equals(device.Name, device.Id, StringComparison.Ordinal)
                ? device.Id
                : $"{device.Id} — {device.Name}";
            options.Add(new GpuDeviceOption(device.Id, label));
        }

        string? fallback = GameSettings.NormalizeVulkanDevice(effectiveDevice);
        if (fallback is not null && seen.Add(fallback))
        {
            options.Add(new GpuDeviceOption(fallback, fallback));
        }

        return options;
    }

    private int IndexOfGpuDeviceOption(int layers, string? device)
    {
        if (layers <= 0)
        {
            return 0; // Auto — the device row is dimmed on CPU-only layers anyway.
        }

        string? normalized = GameSettings.NormalizeVulkanDevice(device);
        for (int i = 0; i < _gpuDeviceOptions.Count; i++)
        {
            if (string.Equals(_gpuDeviceOptions[i].Device, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>The read-only config box's Vulkan line, reflecting the draft inference type + GPU picks.</summary>
    private string DraftVulkanConfigLabel()
    {
        if (EffectiveGpuLayers() <= 0)
        {
            return Loc.Get("Settings_GpuCpuOnly");
        }

        if (_inferenceTypePick != InferenceType.Vulkan)
        {
            return NotApplicable;
        }

        return CurrentGpuDeviceOption().Device ?? VulkanDefault;
    }
}
