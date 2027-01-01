using System.Diagnostics;
using System.Text;
using LlmRpg.Inference;
using LlmRpg.Inference.Headless;

// Headless smoke test for the Raon dialogue engine — no display required.
//
// Runs the same 3-turn NPC test as the session-1 spikes through
// RaonDialogueEngine and asserts the contract:
//   - every reply is non-empty,
//   - no thinking/control-token text leaks into replies,
//   - replies respect the output cap (loose character bound),
//   - canned mode serves the profile's canned lines.
//
// Usage:
//   dotnet run --project tests/LlmRpg.Inference.Headless -- [--gpu] [--device Vulkan1]
//        [--mode auto|inprocess|sidecar|canned] [--model PATH] [--native PATH]
//        [--server PATH] [--port N] [--actions] [--npcs id1,id2] [--reasoning-budget N]
//
//   --backend-selection runs the native-backend selection policy checks
//        (BackendSelectionChecks) and exits; no native library is loaded.
//   --inference-type vulkan|cuda12|cuda13|cpu selects RaonOptions.InferenceType
//        for the engine smoke (default vulkan).
//   --actions runs the golden sections (ActionGoldens) and exits;
//   it takes precedence over the engine smoke below. Its LAST section
//   (live-model) is MODEL-GATED: it runs ONLY when at least one
//   live-model arg (--gpu/--device/--model/--native/--server/--mode) was
//   passed explicitly — plain --actions prints "live-model: SKIPPED (no
//   model)" and passes. --npcs id1,id2 subsets the live section's roster
//   (an unknown id → stderr + exit 2, the house arg-error precedent).
//
// Defaults: model/native/server from ~/.local/share/llm-rpg (XDG_DATA_HOME if
// set); mode auto; CPU (0 layers). --gpu offloads all layers to the default
// device choice; --device pins one. On the dev machine the default choice
// failed context creation — use --device Vulkan1 (the free Arc B580).

const string Persona =
    "You are Maren, a weathered blacksmith in a small coastal town. " +
    "The player has just walked into your forge for the first time. " +
    "Respond in character, in at most two sentences.";

string[] CannedLines =
[
    "Maren glances up from the anvil but says nothing.",
    "*The forge hisses quietly. Maren studies you without speaking.*",
];

string[] Turns =
[
    "Hello? Is anyone there?",
    "What is your name, and what do you do here?",
    "Sell me a sword, but keep it under 30 words.",
];

// Args.

string dataDir =
    Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg
        ? xdg
        : Path.Combine(Environment.GetEnvironmentVariable("HOME") ?? "/root", ".local", "share");
string nativeDir = Path.Combine(dataDir, "llm-rpg", "raon-native", "linux-x64");

string modelPath = Path.Combine(dataDir, "llm-rpg", "models", "raon-1-nano-Q4_K_M.gguf");
string? nativePath = null; // NuGet LLamaSharp.Backend.Vulkan supplies mainline natives; --native overrides.
string? serverPath = Path.Combine(nativeDir, "llama-server");
RaonBackendMode mode = RaonBackendMode.Auto;
int gpuLayers = 0;
string? device = null;
int port = 8123;
int? reasoningBudget = null;
bool actionsMode = false;
bool backendSelectionMode = false;
LlmRpg.Core.Settings.InferenceType inferenceType = LlmRpg.Core.Settings.InferenceTypes.Default;
string? npcsArg = null;

// Live-model opt-in flags: set when the caller passes a
// live-model arg EXPLICITLY. The value-requiring flags (--model/--native/
// --server) set only when their value is consumed — a bare flag with no
// value never opts in (the house's silent-ignore precedent keeps the
// smoke's behavior safe).
bool gpuFlag = false;
bool deviceFlag = false;
bool modelFlag = false;
bool nativeFlag = false;
bool serverFlag = false;
bool modeFlag = false;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--gpu":
            gpuLayers = 99;
            gpuFlag = true;
            break;
        case "--device":
            device = args.Length > i + 1 ? args[++i] : "Vulkan1";
            deviceFlag = true;
            break;
        case "--mode":
            if (args.Length > i + 1)
            {
                mode = args[++i].ToLowerInvariant() switch
                {
                    "inprocess" => RaonBackendMode.InProcessOnly,
                    "sidecar" => RaonBackendMode.SidecarOnly,
                    "canned" => RaonBackendMode.CannedOnly,
                    _ => RaonBackendMode.Auto,
                };
                modeFlag = true;
            }
            break;
        case "--model":
            if (args.Length > i + 1)
            {
                modelPath = args[++i];
                modelFlag = true;
            }
            break;
        case "--native":
            if (args.Length > i + 1)
            {
                nativePath = args[++i];
                nativeFlag = true;
            }
            break;
        case "--server":
            if (args.Length > i + 1)
            {
                serverPath = args[++i];
                serverFlag = true;
            }
            break;
        case "--port":
            if (args.Length > i + 1 && int.TryParse(args[++i], out var p)) port = p;
            break;
        case "--reasoning-budget":
            if (args.Length > i + 1 && int.TryParse(args[++i], out var rb)) reasoningBudget = rb;
            break;
        case "--npcs":
            if (args.Length > i + 1) npcsArg = args[++i];
            break;
        case "--actions":
            actionsMode = true;
            break;
        case "--backend-selection":
            backendSelectionMode = true;
            break;
        case "--inference-type":
            if (args.Length > i + 1)
            {
                string raw = args[++i].ToLowerInvariant();
                if (raw is not ("vulkan" or "cuda12" or "cuda13" or "cpu"))
                {
                    Console.Error.WriteLine($"unknown --inference-type: {raw} (expected vulkan|cuda12|cuda13|cpu)");
                    return 2;
                }

                inferenceType = LlmRpg.Core.Settings.InferenceTypes.Parse(raw);
            }

            break;
        default:
            Console.Error.WriteLine($"unknown arg: {args[i]}");
            return 2;
    }
}

// --npcs: the live section's NPC subset — comma-separated roster ids,
// validated HERE (the house arg-error precedent: an unknown id → stderr +
// exit 2), regardless of mode.
IReadOnlyList<string>? npcIds = null;
if (npcsArg is not null)
{
    IReadOnlyList<NpcProfile>? rosterForIds = NpcRoster.LoadDefault();
    if (rosterForIds is null)
    {
        Console.Error.WriteLine("--npcs: could not resolve the NPC roster to validate ids.");
        return 2;
    }

    var knownIds = new HashSet<string>(
        rosterForIds.Select(npc => npc.Id ?? npc.Name), StringComparer.Ordinal);
    var ids = new List<string>();
    foreach (string raw in npcsArg.Split(
        ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        if (!knownIds.Contains(raw))
        {
            Console.Error.WriteLine($"unknown npc id: {raw}");
            return 2;
        }

        ids.Add(raw);
    }

    if (ids.Count == 0)
    {
        Console.Error.WriteLine("--npcs: no ids parsed (expected a comma-separated list, e.g. guildmaster,priest).");
        return 2;
    }

    npcIds = ids;
}

// --backend-selection takes precedence: pure policy checks, no native load.
if (backendSelectionMode)
{
    return BackendSelectionChecks.Run();
}

// --actions takes precedence over the engine smoke: run the golden sections
// and exit. The live-model args (parsed above) feed the model-gated
// live-model section: it runs ONLY when the
// caller passed at least one live arg explicitly; plain --actions skips it.
if (actionsMode)
{
    bool liveOptIn = gpuFlag || deviceFlag || modelFlag || nativeFlag || serverFlag || modeFlag;
    var live = new LiveConfig(
        modelPath,
        nativePath,
        serverPath,
        gpuLayers,
        device,
        mode,
        port,
        reasoningBudget,
        liveOptIn,
        npcIds);
    return ActionGoldens.Run(live);
}

var options = new RaonOptions
{
    ModelPath = modelPath,
    NativeLibraryPath = File.Exists(nativePath) ? nativePath : null,
    SidecarServerPath = File.Exists(serverPath) ? serverPath : null,
    BackendMode = mode,
    InferenceType = inferenceType,
    GpuLayerCount = gpuLayers,
    VulkanDeviceName = device,
    SidecarPort = port,
    Log = msg => Console.WriteLine(msg),
};

Console.WriteLine($"[harness] mode={mode}, inferenceType={LlmRpg.Core.Settings.InferenceTypes.ToPersistedValue(inferenceType)}, gpuLayers={gpuLayers}, device={device ?? "(default)"}");
Console.WriteLine($"[harness] model={modelPath} (exists={File.Exists(modelPath)})");

using var engine = new RaonDialogueEngine(options);
engine.RegisterNpc(new NpcProfile("maren", Persona, CannedLines));
await engine.StartAsync();

bool cannedMode = !engine.IsModelActive;
Console.WriteLine($"[harness] active backend: {engine.ActiveBackendName ?? "(canned lines)"}");
Console.WriteLine();

int failures = 0;

for (int i = 0; i < Turns.Length; i++)
{
    var sw = Stopwatch.StartNew();
    var sb = new StringBuilder();
    await foreach (var chunk in engine.AskAsync("maren", Turns[i]))
    {
        sb.Append(chunk);
    }
    sw.Stop();
    var reply = sb.ToString().Trim();

    Console.WriteLine($"--- turn {i + 1} ({sw.ElapsedMilliseconds} ms) ---");
    Console.WriteLine($"[player] {Turns[i]}");
    Console.WriteLine($"[maren] {reply}");

    if (cannedMode)
    {
        if (!CannedLines.Contains(reply))
        {
            Console.WriteLine("[FAIL] canned mode served an unexpected line.");
            failures++;
        }
    }
    else
    {
        if (reply.Length == 0)
        {
            Console.WriteLine("[FAIL] empty reply.");
            failures++;
        }
        if (reply.Contains("<|") || reply.Contains("<think>") || reply.Contains("</think>"))
        {
            Console.WriteLine("[FAIL] control/think token leaked into the reply.");
            failures++;
        }
        // 160-token cap ≈ a few hundred chars; be loose.
        if (reply.Length > 800)
        {
            Console.WriteLine($"[FAIL] reply too long ({reply.Length} chars) — EOS stop suspect.");
            failures++;
        }
        if (i == 1 && !reply.Contains("aren", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("[WARN] turn 2 did not mention the NPC's name (continuity?).");
        }
    }
    Console.WriteLine();
}

// Extra turn in the same session (the scaffold path keeps one active session per
// NPC) — checks ongoing-session continuity and that nothing crashes.
{
    var sw = Stopwatch.StartNew();
    var sb = new StringBuilder();
    await foreach (var chunk in engine.AskAsync("maren", "One more thing — how much for the sword?"))
    {
        sb.Append(chunk);
    }
    sw.Stop();
    Console.WriteLine($"--- extra turn after 3 scripted turns ({sw.ElapsedMilliseconds} ms) ---");
    Console.WriteLine($"[maren] {sb.ToString().Trim()}");
    Console.WriteLine();
}

Console.WriteLine(failures == 0 ? "[harness] OK" : $"[harness] {failures} failure(s).");
return failures == 0 ? 0 : 1;
