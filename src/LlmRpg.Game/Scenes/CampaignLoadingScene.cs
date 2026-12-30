using System.Collections.Concurrent;
using LlmRpg.Core;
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

// M6 T2.3 — the campaign loading scene (spec §5.1 L117–125, §6.2, §13.1;
// D3, D4, D14): the CHRONICLER-ATTEMPT loading screen. TitleScene (T2.4)
// constructs this scene ONLY when the chronicler path is chosen — the D3
// stub fast path stays synchronous in TitleScene and never enters here; this
// scene does NOT consult LLMRPG_ARC.
//
// WORKER TASK (ctor — §17 threading contract): the ctor starts ONE
// thread-pool task (Task.Run — model work NEVER runs on the render thread;
// D2: the adapter's blocking Request is called from inside that worker):
//   1. RaonRuntimeConfig.Build(rosterLoaded: true) → RaonDialogueEngine →
//      ChroniclerCallAdapter. The adapter OWNS the engine (Dispose disposes
//      it — do not separately dispose the engine); the using scope ends on
//      the worker after generation completes.
//   2. await adapter.StartAsync(); check adapter.ModelAvailable (true only
//      after a real backend loaded — D3/D4).
//      Build(rosterLoaded: true) decision: the bool selects the shared
//      ActionGrammar.DialogArray — the verified chronicler/epilogue action-
//      array protocol (accepts string set_flag values + the action types +
//      think-aware root; m3 D8). The roster itself is irrelevant to
//      generation and is not loaded here.
//   3. D4 mapping — campaign creation NEVER fails on the LLM path:
//      - engine setup/start throws OR !ModelAvailable → enqueue
//        "no model — stub arc written" and create with Arc: null (stub);
//      - model available → ChroniclerArcGenerator(adapter, progress →
//        ConcurrentQueue<string>) → CampaignFactory.Create(Arc: generator);
//        the generator's "Quest {k+1} of {N} written…" callback lines are
//        enqueued verbatim;
//      - ANY chronicler-generation exception (adapter throw,
//        ChroniclerGenerationException, anything) → enqueue
//        "chronicler failed — stub arc written" and create with Arc: null;
//      - if even the stub creation throws → REAL failure result (error
//        message → Update calls onError + pops back to the title).
//   4. The worker writes the immutable result record LAST (volatile field —
//      the §17 buffered-event pattern, pointer-LAST; D14 abandonment-safe:
//      the task's writes are atomic + pointer-LAST, so abandoning the screen
//      never leaves a half-pointed campaign on disk).
//
// COMPLETION DRAIN (Update — render thread, NO locks): each frame drains the
// ConcurrentQueue progress lines into a capped render-thread list (oldest-
// first) and, once the volatile result is non-null, performs the explicit
// completion handoff: host.TryLoadCampaign (render-thread file IO — the
// card-sanctioned explicit action; the host method is all-or-nothing + runs
// QuestOps.EvaluateQuests) → pop self → push TownScene (the castle reveal:
// TownScene's label reads meta.CastleVariant — the Chronicler's pick, D14).
// Real failure → onError?.Invoke(message) + pop self (the title re-shows and
// toasts via the callback; town is never pushed). A _handled bool guards
// against double handling; no Autosave is called here.
//
// INPUT: Esc is INERT for the scene's whole life — Update ignores the
// keyboard while generation runs (D14: abandonment is safe because the
// worker's writes are atomic + pointer-LAST; there is no cancel — the
// generation runs to completion on the pool). ExitRequested is always false:
// the scene never exits the game — it pops or transitions to town.

/// <summary>
/// M6 T2.3 — the campaign loading scene (spec §5.1, §6.2, §13.1; D3, D4,
/// D14): shows the §5.1 chronicle line, live progress lines from the
/// <see cref="ChroniclerArcGenerator"/> callback and the dim CPU-minutes
/// note while a background thread-pool task runs the Chronicler generation
/// + <see cref="CampaignFactory.Create"/>. On completion the render thread
/// loads the new campaign through <see cref="TownGame.TryLoadCampaign"/> and
/// pushes <see cref="TownScene"/> (the castle reveal); on a real creation
/// failure it invokes the onError callback and pops back to the title.
/// </summary>
/// <remarks>
/// <para>
/// Chronicler-attempt path ONLY (D3): the stub fast path stays synchronous
/// in TitleScene — this scene never consults <c>LLMRPG_ARC</c>. Internal
/// stub fallback on setup/start failure, <c>!ModelAvailable</c> or any
/// generation exception (D4 — creation never fails on the LLM path).
/// </para>
/// <para>
/// Threading contract (§17, D2/D14): the ctor starts a <c>Task.Run</c>
/// worker; the worker alone touches the engine/adapter/factory and writes
/// the progress queue + the volatile result (LAST write, pointer-LAST). The
/// render thread's <see cref="Update"/> drains the queue and reads the
/// result without locks; <see cref="Draw"/> reads render-thread state only.
/// </para>
/// <para>
/// Esc is inert while generation runs (D14 abandonment-safe); <see
/// cref="ExitRequested"/> stays false — the scene pops or transitions, it
/// never exits the game.
/// </para>
/// </remarks>
public sealed class CampaignLoadingScene : ITownScene
{
    // ═══ Tunable constants (ONE block per file — the card's rule) ═══

    // The virtual canvas (VirtualScreen 1024×576 UI units) — the layout anchors below.

    // Layout anchors — the centered card panel (the §5.1 line + the progress
    // block inside it — the title-screen chrome language) and the
    // bottom-anchored dim CPU note.
    private const int PanelY = 170; // the panel's top edge
    private const int PanelWidth = 680; // the panel width (centered)
    private const int PanelX = (VirtualScreen.Width - PanelWidth) / 2;
    private const int PanelPad = 24; // the panel's inner padding
    private const int PanelCorner = 24; // the card-border corner size
    private const float TitleScale = 0.95f; // the §5.1 line's scale
    private const float RowScale = 0.72f; // the progress lines' scale
    private const float NoteScale = 0.62f; // the CPU note's scale

    // The progress list cap (render-thread list — oldest-first, the newest
    // lines kept when the cap overflows).
    private const int MaxProgressLines = 8;

    // Copy — the card's verbatim strings (§5.1 line, D4 fallback lines, the
    // §13.1 CPU-minutes note; the ellipsis is U+2026 and the dashes U+2014).
    private const string ChroniclerFailedLine = "chronicler failed — stub arc written";

    // Game1's background (the POC-2 dark warm tone every scene clears with).
    private static readonly Color BackgroundColor = new(24, 22, 20);

    /// <summary>
    /// The volatile completion slot (§17 buffered-event pattern): the worker
    /// constructs the immutable record, enqueues the final progress line,
    /// then writes this field LAST; Update reads it once (reference writes
    /// are atomic; the field is volatile). Null until the worker finishes.
    /// </summary>
    private volatile LoadingResult? _result;

    private readonly TownGame _host;
    private readonly string _name;
    private readonly long _seed;
    private readonly ThemePack _pack;
    private readonly string _language;
    private readonly Action<string>? _onError;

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

    // The title-screen chrome art (LoadContent — the T4.1 LoadContent-only
    // contract): the 1×1 white texture every fill/border tints from, the
    // full-window backdrop and the layered card-border art (absent → the
    // gradient placeholder / the procedural border, rule 9).
    private Texture2D _whiteTexture = null!;
    private Texture2D? _backdrop;
    private HeroCardArtSet _cardArt = HeroCardArtSet.Empty;

    /// <summary>
    /// The immutable completion result the worker publishes LAST: either a
    /// created campaign (<see cref="Summary"/> non-null) or a real failure
    /// (<see cref="Error"/> non-null — even the stub creation threw).
    /// </summary>
    private sealed record LoadingResult(CampaignSummary? Summary, string? Error);

    /// <summary>
    /// Creates the loading scene and starts the background Chronicler
    /// generation on the thread pool (never on the render thread — §17/D2).
    /// Chronicler-attempt path ONLY (D3): TitleScene constructs this scene
    /// only when the chronicler path is chosen; the stub fast path stays
    /// synchronous in TitleScene. The worker builds its own options/engine/
    /// adapter, falls back to the stub arc on no-model / generation failure
    /// (D4), and writes the completion result LAST (D14 pointer-LAST —
    /// abandoning the scene is safe; Esc is inert here).
    /// </summary>
    /// <param name="host">
    /// The town host — the repository the factory writes through and the
    /// scene stack this scene pops/pushes on completion.
    /// </param>
    /// <param name="name">The campaign name captured from the title flow.</param>
    /// <param name="seed">
    /// The campaign seed captured in the title flow (the accepted roll or
    /// the typed value): it drives the procedural generation AND the
    /// Chronicler prompts (the seed line in the outline/story-quest calls).
    /// </param>
    /// <param name="onError">
    /// The real-failure callback (created/load failed — the title re-shows
    /// and toasts the message); may be null.
    /// </param>
    /// <param name="language">
    /// The generation language id selected in the title flow (defaults to
    /// English); stored on campaign.json and passed into every generation prompt.
    /// </param>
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
        _logFilePath = Path.Combine(host.Repository.Root, "logs", "campaign-generation.log");
        Log($"========== NEW CAMPAIGN GENERATION ==========");
        Log($"name=\"{name}\" seed={seed} pack={pack.Id} ({pack.Name}) language={_language} log={_logFilePath}");

        // §17/D2 — model work NEVER runs on the render thread. The worker
        // catches every exception into the result record (no unobserved
        // task exception; never crashes the process).
        _ = Task.Run(RunGenerationAsync);
    }

    /// <summary>
    /// The scene never exits the game — always false (never set). Dismiss is
    /// never game exit: the scene either transitions to <see
    /// cref="TownScene"/> or pops itself back to the title.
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
    /// Creates the 1×1 white texture + loads the title-screen chrome art
    /// through the host-owned <see cref="AssetLoader"/> (the T4.1
    /// LoadContent-only contract): the full-window backdrop + the layered
    /// card-border art — the scene wears the title's dressing (the
    /// chronicler generation runs behind the title flow). Absent files
    /// degrade to the gradient placeholder / the procedural border
    /// (rule 9). The host provides the shared SpriteBatch + Dialogue font.
    /// </summary>
    public void LoadContent(ContentManager content, GraphicsDevice graphicsDevice)
    {
        _whiteTexture = new Texture2D(graphicsDevice, 1, 1);
        _whiteTexture.SetData(new[] { Color.White });

        _backdrop = TownChrome.LoadBackdrop(_host.Assets, TownChrome.TitleBackdropPath);
        _cardArt = HeroCardArt.Load(_host.Assets);
    }

    /// <summary>
    /// One frame of scene logic — no locks, render-thread state only: drains
    /// the worker's progress queue into the capped list (oldest-first), then
    /// handles the completion result once. Esc is INERT (the keyboard is
    /// ignored — D14: the worker's writes are atomic + pointer-LAST, so
    /// abandonment-safe). The completion handoff's <see
    /// cref="TownGame.TryLoadCampaign"/> call is the card-sanctioned explicit
    /// render-thread file IO (the all-or-nothing five-file load + refresh);
    /// nothing else here touches the filesystem.
    /// </summary>
    /// <param name="keyboard">The frame's keyboard state (ignored — Esc inert).</param>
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
    /// One frame of scene rendering — clear + the title-screen chrome
    /// (backdrop + outer frame) + the chronicle card panel (the centered
    /// §5.1 line + the progress lines inside it, oldest-first) + the dim
    /// §13.1 CPU note, ONE Begin/End per frame. A null font degrades to the
    /// cleared screen only (the host logged the failure — TitleScene
    /// precedent). No file IO.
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
        int rowsBlock = (int)Math.Ceiling(Math.Max(1, _lines.Count) * rowSpacing);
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
        IEnumerable<string> bodyLines = _errorMessage is null ? _lines : WrapError(font, _errorMessage, PanelWidth - 2 * PanelPad);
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
        batch.DrawString(
            font, note, new Vector2((VirtualScreen.Width - noteW) / 2f, noteY), GothicUi.MutedText,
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
    /// The worker task body (thread pool — §17/D2): builds its own options/
    /// engine/adapter (adapter ownership: its Dispose disposes the engine),
    /// starts it, and runs the D4 mapping — chronicler generation when a
    /// model is available, stub fallback on no-model OR any generation
    /// exception, and a REAL failure only when even the stub creation throws.
    /// Every exception is caught and stored in the result; the result write
    /// is the LAST write after the final progress enqueue (pointer-LAST).
    /// </summary>
    private async Task RunGenerationAsync()
    {
        ThemePackRegistry.Set(_pack);
        CampaignSummary? summary = null;
        string? error = null;

        try
        {
            long seed = _seed; // the title flow's seed — procedural generation + the prompts
            Log($"generation start: seed={seed} pack={_pack.Id}");
            // Dialogue phases return raw prose (+ optional fenced JSON events),
            // so the global JSON-object grammar must stay OFF for generation.
            RaonOptions options = RaonRuntimeConfig.Build(
                rosterLoaded: false,
                jsonGrammar: false,
                backendOverride: _host.BackendOverride,
                gpuOverride: _host.GpuOverride,
                log: message => Log("[llm] " + message));
            Log($"options: model={options.ModelPath} modelExists={File.Exists(options.ModelPath)} backend={options.BackendMode} gpuLayers={options.GpuLayerCount} device={options.VulkanDeviceName ?? "(auto)"} context={options.ContextSize} temp={options.Temperature} grammar={(options.Grammar is null ? "none" : "jsonObject")} sidecar={(options.SidecarServerPath ?? "(none)")}");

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
