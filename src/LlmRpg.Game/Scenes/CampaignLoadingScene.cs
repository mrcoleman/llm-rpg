using System.Collections.Concurrent;
using LlmRpg.Core;
using LlmRpg.Core.Settings;
using LlmRpg.Core.Story;
using LlmRpg.Core.Themes;
using LlmRpg.Game.Assets;
using LlmRpg.Game.Localization;
using LlmRpg.Inference;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using LlmRpg.Game.Ui;

namespace LlmRpg.Game.Scenes;

// CampaignLoadingScene — campaign loading / multi-phase generation screen.
// TitleScene constructs it for every new campaign; it never consults
// LLMRPG_ARC. The ctor starts ONE Task.Run worker (model work never runs on
// the render thread): Build options -> engine -> ChroniclerCallAdapter
// (the adapter owns the engine), one startup retry + best-effort warmup,
// CampaignScriptGenerator, then CampaignFactory.Create. NO stub fallback:
// a no-model startup, generation or factory failure becomes the error
// result; the render thread shows the error screen and Enter/Esc exits.
// The worker writes the immutable result LAST (volatile, pointer-LAST),
// so abandoning the scene never leaves a half-pointed campaign on disk.
// Update drains the progress queue (no locks) and, on completion, does the
// explicit render-thread TryLoadCampaign handoff -> pop self -> TownScene.
// While generation runs the keyboard is inert; on the error screen
// Enter/Esc sets ExitRequested.

/// <summary>
/// Shows the chronicle line and live generation progress while a worker
/// thread runs the multi-phase generation + <see cref="CampaignFactory.Create"/>.
/// On completion the render thread loads the campaign through
/// <see cref="TownGame.TryLoadCampaign"/> and pushes <see cref="TownScene"/>.
/// Failures show an error screen (Enter/Esc → exit); there is no stub fallback.
/// </summary>
public sealed class CampaignLoadingScene : ITownScene
{
    // Tunable constants.

    // Layout anchors — centered card panel + bottom-anchored dim CPU note
    // in a bordered box (VirtualScreen 1024×576 UI units).
    private const int PanelY = 170; // the panel's top edge
    private const int PanelWidth = 680; // the panel width (centered)
    private const int PanelX = (VirtualScreen.Width - PanelWidth) / 2;
    private const int PanelPad = 24; // the panel's inner padding
    private const int PanelCorner = 24; // the card-border corner size
    private const float TitleScale = 0.95f; // the §5.1 line's scale
    private const float RowScale = 0.72f; // the progress lines' scale
    private const float NoteScale = 0.62f; // the CPU note's scale
    private const int NotePadX = 14; // the bottom note box's horizontal padding
    private const int NotePadY = 8; // the bottom note box's vertical padding

    // The progress list cap (render-thread list — oldest-first, the newest
    // lines kept when the cap overflows).
    private const int MaxProgressLines = 8;

    private const string ChroniclerFailedLine = "chronicler failed — stub arc written";

    // Background clear colour (letterbox bars only).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// Volatile completion slot: the worker writes it LAST (pointer-LAST);
    /// null until the worker finishes.
    /// </summary>
    private volatile LoadingResult? _result;

    private readonly TownGame _host;
    private readonly string _name;
    private readonly long _seed;
    private readonly ThemePack _pack;
    private readonly string _language;
    private readonly Action<string>? _onError;
    private readonly string _modelsDirectory;
    private readonly string? _selectedModelFile;
    private readonly string? _selectedVulkanDevice;
    private readonly int _selectedGpuLayers;
    private readonly InferenceType _selectedInferenceType;

    // Worker-written progress (thread-safe ConcurrentQueue — no locks in
    // Update) and its render-thread drained mirror (capped, oldest-first).
    private readonly ConcurrentQueue<string> _progress = new();
    private readonly List<string> _lines = [];

    // Guards double handling of the result on the render thread.
    private bool _handled;

    private bool _exitRequested;
    private string? _errorMessage;
    private KeyboardState _previousKeyboard = new();
    private readonly object _logSync = new();
    private readonly string _logFilePath;

    // The title-screen chrome art (LoadContent — the LoadContent-only
    // contract): the 1×1 white texture every fill/border tints from, the
    // full-window backdrop and the layered card-border art (absent → the
    // gradient placeholder / the procedural border, rule 9).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// The immutable completion result the worker publishes LAST: either a
    /// created campaign (<see cref="Summary"/> non-null) or a real failure
    /// (<see cref="Error"/> non-null — a no-model startup, a generation
    /// exception or a factory exception).
    /// </summary>
    private sealed record LoadingResult(CampaignSummary? Summary, string? Error);

    /// <summary>
    /// Starts the background generation on the thread pool (never on the
    /// render thread). The worker writes the completion result LAST
    /// (pointer-LAST); failures become the error result (no stub fallback).
    /// </summary>
    /// <param name="host">
    /// The town host — the repository the factory writes through and the
    /// scene stack this scene pops/pushes on completion.
    /// </param>
    /// <param name="name">The campaign name captured from the title flow.</param>
    /// <param name="seed">Campaign seed from the title flow; drives procedural generation and the generation prompts.</param>
    /// <param name="onError">Reserved; the error path surfaces the message in-scene instead of invoking it.</param>
    /// <param name="language">Generation language id from the title flow (defaults to English); stored on campaign.json.</param>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public CampaignLoadingScene(
        TownGame host,
        string name,
        long seed,
        ThemePack pack,
        Action<string>? onError,
        string language = CampaignLanguages.English)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(pack);

        _host = host;
        _name = name;
        _seed = seed;
        _pack = pack;
        _language = CampaignLanguages.Normalize(language);
        _onError = onError;
        _modelsDirectory = ModelCatalog.ModelsDirectory(host.Repository.Root);
        _selectedModelFile = host.Settings.ModelFile;
        _selectedVulkanDevice = host.Settings.VulkanDevice;
        _selectedGpuLayers = host.Settings.GpuLayers;
        _selectedInferenceType = host.Settings.InferenceType;
        _logFilePath = Path.Combine(host.Repository.Root, "logs", "campaign-generation.log");
        Log($"========== NEW CAMPAIGN GENERATION ==========");
        Log($"name=\"{name}\" seed={seed} pack={pack.Id} ({pack.Name}) language={_language} log={_logFilePath}");

        // Model work never runs on the render thread; the worker catches
        // every exception into the result record.
        _ = Task.Run(RunGenerationAsync);
    }

    /// <summary>
    /// False while generation runs or on the success path (the scene pops
    /// or transitions to <see cref="TownScene"/>). On the ERROR screen
    /// Enter/Esc sets it → the host exits the game (the failure is
    /// terminal).
    /// </summary>
    public bool ExitRequested => _exitRequested;

    private void Log(string message)
    {
        string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";
        lock (_logSync)
        {
            Console.WriteLine(line);
            try
            {
                string? dir = Path.GetDirectoryName(_logFilePath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                File.AppendAllText(_logFilePath, line + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[loading] log file write failed: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Creates the 1×1 white texture and loads the title-screen chrome art
    /// (LoadContent only). Absent files degrade to the placeholder / border.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _backdrop = TownChrome.LoadBackdrop(_host.Assets, TownChrome.TitleBackdropPath);
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// Drains the progress queue and handles the completion result once.
    /// Keyboard is inert while generation runs; on the error screen
    /// Enter/Esc sets ExitRequested. The only file IO is the explicit
    /// <see cref="TownGame.TryLoadCampaign"/> handoff.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (ignored while generation runs; Enter/Esc dismiss the error screen).</param>
    public void Update(KeyboardState keyboard)
    {
        DrainProgress();

        if (_errorMessage is not null)
        {
            if (UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Enter)
                || UiKit.JustPressed(keyboard, _previousKeyboard, Keys.Escape))
            {
                _exitRequested = true;
            }

            _previousKeyboard = keyboard;
            return;
        }

        LoadingResult? result = _result;
        if (result is null || _handled)
        {
            _previousKeyboard = keyboard;
            return;
        }

        _handled = true;

        if (result.Summary is { } summary)
        {
            Log($"load campaign: begin campaignId={summary.Id}");
            if (_host.TryLoadCampaign(summary.Id, out string? loadError))
            {
                Log("load campaign: OK — entering town");
                _host.PopScene();
                _host.PushScene(new TownScene(_host));
            }
            else
            {
                _errorMessage = loadError ?? Loc.Get("Loading_FallbackLoadError");
                Log($"load campaign: FAILED: {_errorMessage}");
            }
        }
        else
        {
            _errorMessage = result.Error ?? Loc.Get("Loading_FallbackError");
            Log($"generation failed UI: {_errorMessage}");
        }

        _previousKeyboard = keyboard;
    }

    /// <summary>
    /// Renders the chrome, chronicle panel and progress lines (one
    /// Begin/End). A null font degrades to the cleared screen only.
    /// </summary>
    public void Draw(GraphicsDevice graphicsDevice)
    {
        graphicsDevice.Clear(BackgroundColor);

        SpriteFont? font = _host.Font;
        if (font is null)
        {
            return; // font unavailable — cleared screen only
        }

        SpriteBatch batch = _host.Batch;
        VirtualScreen.Begin(batch, graphicsDevice);

        // The title-screen chrome (the shared dressing) with the chronicle
        // panel on top.
        TownChrome.DrawBackdrop(batch, _whiteTexture, _backdrop);
        TownChrome.DrawOuterFrame(batch, _whiteTexture, _cardArt);

        // The panel hugs the progress block (one row's worth of space is
        // reserved while the list is still empty — a stable size at start).
        float lineHeight = font.LineSpacing;
        int headerH = (int)Math.Ceiling(lineHeight * TitleScale);
        float rowSpacing = lineHeight * RowScale + 5f;
        string headerText = _errorMessage is null
            ? Loc.Get("Loading_ChronicleLoadingLine")
            : Loc.Get("Loading_ErrorHeader");
        // Size the panel to the lines actually drawn: on failure the error
        // wraps to however many rows it needs, not to _lines.Count.
        List<string> bodyLines = _errorMessage is null
            ? new List<string>(_lines)
            : WrapError(font, _errorMessage, PanelWidth - 2 * PanelPad).ToList();
        int rowsBlock = (int)Math.Ceiling(Math.Max(1, bodyLines.Count) * rowSpacing);
        int panelHeight = PanelPad + headerH + 14 + rowsBlock + PanelPad;
        Rectangle panel = new(PanelX, PanelY, PanelWidth, panelHeight);
        TownChrome.DrawCardPanel(batch, _whiteTexture, _cardArt, panel, inflate: 0, corner: PanelCorner);

        float lineW = font.MeasureString(headerText).X * TitleScale;
        float lineX = (VirtualScreen.Width - lineW) / 2f;
        float lineY = PanelY + PanelPad;
        batch.DrawString(
            font, headerText, new Vector2(lineX + 2, lineY + 2), Color.Black * 0.7f,
            0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);
        batch.DrawString(
            font, headerText, new Vector2(lineX, lineY), GothicUi.GoldBright,
            0f, Vector2.Zero, TitleScale, SpriteEffects.None, 0f);

        // The progress lines (oldest-first) inside the panel; on failure the
        // error message is wrapped in the same panel and the screen waits
        // for Enter/Esc before quitting.
        float y = lineY + headerH + 14;
        foreach (string line in bodyLines)
        {
            batch.DrawString(
                font, line, new Vector2(panel.X + PanelPad + 4, y), GothicUi.Ivory,
                0f, Vector2.Zero, RowScale, SpriteEffects.None, 0f);
            y += rowSpacing;
        }

        string note = _errorMessage is null
            ? Loc.Get("Loading_CpuNote")
            : Loc.Get("Loading_ErrorHint");
        float noteW = font.MeasureString(note).X * NoteScale;
        float noteY = VirtualScreen.Height - 26;
        // The bottom note sits in its own bordered box (UiKit.DrawBox) so it
        // is not bare text over the backdrop; the text position is unchanged.
        Rectangle noteBox = new(
            (int)Math.Round((VirtualScreen.Width - noteW) / 2f - NotePadX),
            (int)Math.Round(noteY - NotePadY),
            (int)Math.Ceiling(noteW) + 2 * NotePadX,
            (int)Math.Ceiling(font.LineSpacing * NoteScale) + 2 * NotePadY);
        UiKit.DrawBox(
            batch, _whiteTexture, noteBox, GothicUi.PanelFill * 0.92f, GothicUi.PanelOuterBorder);
        batch.DrawString(
            font, note, new Vector2(noteBox.X + NotePadX, noteY), GothicUi.MutedText,
            0f, Vector2.Zero, NoteScale, SpriteEffects.None, 0f);

        batch.End();
    }

    private static IEnumerable<string> WrapError(SpriteFont font, string text, float maxWidth)
    {
        var lines = new List<string>();
        string current = "";
        foreach (string word in text.Split(' ', '\n'))
        {
            if (word.Length == 0) continue;
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length == 0 || font.MeasureString(candidate).X * RowScale <= maxWidth)
            {
                current = candidate;
            }
            else
            {
                lines.Add(current);
                current = word;
            }
        }
        if (current.Length > 0) lines.Add(current);
        return lines;
    }

    /// <summary>
    /// Worker body: builds options/engine/adapter (the adapter owns the
    /// engine), starts it (one retry, best-effort warmup), runs generation
    /// + factory create. Failures store the error message; the result write
    /// is the LAST write (pointer-LAST).
    /// </summary>
    private async Task RunGenerationAsync()
    {
        ThemePackRegistry.Set(_pack);
        CampaignSummary? summary = null;
        string? error = null;

        try
        {
            long seed = _seed;
            Log($"generation start: seed={seed} pack={_pack.Id}");
            // Dialogue phases return raw prose, so the JSON-object grammar stays OFF.
            RaonOptions options = RaonRuntimeConfig.Build(
                rosterLoaded: false,
                jsonGrammar: false,
                backendOverride: _host.BackendOverride,
                gpuOverride: _host.GpuOverride,
                log: message => Log("[llm] " + message),
                modelsDirectory: _modelsDirectory,
                selectedModelFile: _selectedModelFile,
                vulkanDeviceOverride: _host.VulkanDeviceOverride,
                selectedVulkanDevice: _selectedVulkanDevice,
                selectedGpuLayers: _selectedGpuLayers,
                inferenceTypeOverride: _host.InferenceTypeOverride,
                selectedInferenceType: _selectedInferenceType);
            Log($"options: model={options.ModelPath} modelExists={File.Exists(options.ModelPath)} backend={options.BackendMode} inferenceType={InferenceTypes.ToPersistedValue(options.InferenceType)} gpuLayers={options.GpuLayerCount} device={options.VulkanDeviceName ?? "(auto)"} context={options.ContextSize} temp={options.Temperature} grammar={(options.Grammar is null ? "none" : "jsonObject")} sidecar={(options.SidecarServerPath ?? "(none)")}");

            // Engine/model startup gets one retry; generation calls each get
            // their own retry inside CampaignScriptGenerator (two attempts).
            bool modelReady = false;
            string lastStartError = Loc.Get("Loading_NoModel");
            for (int attempt = 0; attempt < 2 && !modelReady; attempt++)
            {
                Log($"model startup attempt {attempt + 1}/2: begin");
                try
                {
                    using ChroniclerCallAdapter adapter = new(
                        new RaonDialogueEngine(options),
                        message => Log(message));
                    await adapter.StartAsync().ConfigureAwait(false);
                    Log($"model startup attempt {attempt + 1}/2: StartAsync returned modelAvailable={adapter.ModelAvailable}");
                    if (!adapter.ModelAvailable)
                    {
                        throw new InvalidOperationException(Loc.Get("Loading_NoModel"));
                    }

                    try
                    {
                        await adapter.WarmupAsync().ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        Log($"warmup failed (continuing): {ex.GetType().Name}: {ex.Message}");
                    }

                    modelReady = true;
                    GeneratedCampaign? generated = null;
                    try
                    {
                        var generator = new CampaignScriptGenerator(
                            adapter, _pack, log: message => Log(message));
                        Log("generator: begin");
                        generated = generator.Generate(
                            new CampaignGenerationRequest(_name, seed, _pack.Id, _language),
                            line => _progress.Enqueue(line));
                        Log($"generator: complete storyQuests={generated.Arc.Quests.Count} states={generated.Script.States.Count} sideQuests={generated.Script.SideQuests.Count} epilogueChars={generated.Script.Epilogue.Length}");
                    }
                    catch (Exception ex)
                    {
                        Log($"generator: FAILED\n{ex}");
                        summary = null;
                        error = ex.Message;
                    }

                    if (generated is not null)
                    {
                        try
                        {
                            Log("factory: begin Create");
                            summary = new CampaignFactory().Create(new CampaignOptions(
                                Name: _name,
                                Premise: null, // the creation flow no longer captures a premise
                                Seed: seed,
                                Repo: _host.Repository,
                                Arc: null,
                                ThemePackId: _pack.Id,
                                Script: generated.Script,
                                ArcFile: generated.Arc,
                                Language: _language));
                            Log($"factory: complete campaignId={summary.Id}");
                        }
                        catch (Exception ex)
                        {
                            Log($"factory: FAILED\n{ex}");
                            summary = null;
                            error = ex.Message;
                        }
                    }
                }
                catch (Exception ex)
                {
                    lastStartError = ex.Message;
                    Log($"model startup attempt {attempt + 1}/2: FAILED\n{ex}");
                    if (attempt == 0)
                    {
                        _progress.Enqueue(Loc.Get("Loading_ModelLoadFailedRetrying"));
                    }
                }
            }

            if (!modelReady)
            {
                error = lastStartError;
                Log($"generation aborted: model never became ready: {lastStartError}");
            }
            else if (error is not null)
            {
                Log($"generation aborted: {error}");
            }
        }
        catch (Exception ex)
        {
            summary = null;
            error = ex.Message;
            Log($"generation: UNEXPECTED FAILURE\n{ex}");
        }

        if (summary is not null)
        {
            Log($"generation result: SUCCESS campaignId={summary.Id}");
        }
        else
        {
            Log($"generation result: FAILURE error={error ?? "unknown"}");
        }

        _result = new LoadingResult(summary, error);
    }

    /// <summary>
    /// Drains the worker's progress queue into the capped render-thread list
    /// (oldest-first; when the cap overflows the oldest line is dropped so
    /// the newest progress stays visible). Render thread only — no locks.
    /// </summary>
    private void DrainProgress()
    {
        while (_progress.TryDequeue(out string? line))
        {
            if (_lines.Count >= MaxProgressLines)
            {
                _lines.RemoveAt(0);
            }

            _lines.Add(line);
        }
    }
}
