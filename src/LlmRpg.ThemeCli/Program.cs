using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LlmRpg.Core.Themes;

namespace LlmRpg.ThemeCli;

internal sealed class CliArgs
{
    private static readonly HashSet<string> BooleanFlags = new(StringComparer.Ordinal)
    {
        "--json", "--force", "--strict", "--with-audio", "--dry-run", "--missing",
        "--help", "-h",
    };

    public List<string> Positionals { get; } = [];
    public Dictionary<string, string?> Options { get; } = new(StringComparer.Ordinal);

    public static CliArgs Parse(string[] args)
    {
        var result = new CliArgs();
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--")
            {
                result.Positionals.AddRange(args[(i + 1)..]);
                break;
            }
            if (a.StartsWith("--", StringComparison.Ordinal) || a == "-h")
            {
                int eq = a.IndexOf('=');
                if (eq > 0)
                {
                    result.Options[a[..eq]] = a[(eq + 1)..];
                    continue;
                }
                if (BooleanFlags.Contains(a))
                {
                    result.Options[a] = null;
                    continue;
                }
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    result.Options[a] = args[++i];
                }
                else
                {
                    result.Options[a] = null; // missing value; caller reports
                }
            }
            else
            {
                result.Positionals.Add(a);
            }
        }
        return result;
    }

    public bool Has(string name) => Options.ContainsKey(name);
    public string? Opt(string name) => Options.TryGetValue(name, out string? v) ? v : null;
    public string? OptOrEnv(string name, string envVar, string? fallback = null) =>
        Opt(name) ?? Environment.GetEnvironmentVariable(envVar) ?? fallback;

    public string? RequireOpt(string name)
    {
        if (!Options.TryGetValue(name, out string? v) || string.IsNullOrWhiteSpace(v))
        {
            return null;
        }
        return v;
    }
}

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h" or "help")
        {
            PrintUsage();
            return args.Length == 0 ? 2 : 0;
        }

        string command = args[0];
        CliArgs parsed = CliArgs.Parse(args[1..]);
        try
        {
            return command switch
            {
                "list" => List(parsed),
                "show" => Show(parsed),
                "validate" => Validate(parsed),
                "assets" => Assets(parsed),
                "reindex" => Reindex(parsed),
                "generate" => await Generate(parsed),
                "install" => Install(parsed),
                "uninstall" => Uninstall(parsed),
                "scaffold" => Scaffold(parsed),
                "where" => Where(parsed),
                _ => Unknown(command),
            };
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[themes] error: {ex.Message}");
            return 1;
        }
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"[themes] unknown command: {command}");
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.Error.WriteLine("Usage: llm-rpg-themes <command> [options]");
        Console.Error.WriteLine();
        Console.Error.WriteLine("  list [--json]                              List installed theme packs (built-in + user)");
        Console.Error.WriteLine("  show <id|dir> [--json]                     Show a pack's manifest metadata + art style");
        Console.Error.WriteLine("  validate <id|dir> [--strict] [--json]      Validate pack data/assets (strict: every asset exists)");
        Console.Error.WriteLine("  assets <id|dir> [--missing] [--json]       List required assets (path, kind, present/missing, prompt)");
        Console.Error.WriteLine("  reindex <id|dir>                           Write asset-list.json + asset-manifest.json into the pack");
        Console.Error.WriteLine("  generate <id|dir> [options]                Generate missing assets (restart-safe; existing files skip)");
        Console.Error.WriteLine("      --force                  overwrite existing files");
        Console.Error.WriteLine("      --category <csv>         ui|theme|monster|boss|portrait|castle|town");
        Console.Error.WriteLine("      --kind <csv>             e.g. tileset,boss_art,card_border");
        Console.Error.WriteLine("      --only <substring>       path filter");
        Console.Error.WriteLine("      --limit <N>              stop after N successful generations");
        Console.Error.WriteLine("      --with-audio             write silent WAV placeholders for missing audio slots");
        Console.Error.WriteLine("      --dry-run                show what would be generated/skipped");
        Console.Error.WriteLine("      --endpoint <url>         image API base (default env LLMRPG_IMAGE_ENDPOINT or owner-hosted service)");
        Console.Error.WriteLine("      --model <id>             non-alpha image model (default env LLMRPG_IMAGE_MODEL or krea2-sycl)");
        Console.Error.WriteLine("      --alpha-model <id>       alpha-required image model (default env LLMRPG_ALPHA_IMAGE_MODEL or qwen-image)");
        Console.Error.WriteLine("  install <dir|zip> [--force]                Install/update a pack into the user themes dir");
        Console.Error.WriteLine("  uninstall <id>                             Remove a user-installed pack");
        Console.Error.WriteLine("  scaffold <id> --name <Name> [--from <id>]  Create a new pack directory from a template");
        Console.Error.WriteLine("      [--out <dir>] [--author <text>] [--description <text>]");
        Console.Error.WriteLine("  where                                      Print resolved built-in/user themes roots");
        Console.Error.WriteLine();
        Console.Error.WriteLine("Common: --data-root <dir> overrides the save root used for user themes (<dir>/themes).");
    }

    private static ThemePackStore Store(CliArgs args) =>
        new(
            args.Opt("--builtin-dir") ?? ThemePackStore.ResolveDefaultBuiltInRoot(),
            args.Opt("--themes-dir") ?? ThemePackStore.ResolveUserRoot(args.Opt("--data-root") ?? args.Opt("--root")));

    private static ThemePack ResolvePack(CliArgs args, string token, ThemePackStore store) =>
        Directory.Exists(token) || File.Exists(token)
            ? ThemePackLoader.Load(token)
            : store.Load(token);

    private static string RequirePackArg(CliArgs args, ThemePackStore store)
    {
        if (args.Positionals.Count == 0)
        {
            throw new ArgumentException("Missing theme pack id or directory.");
        }
        return args.Positionals[0];
    }

    private static readonly JsonSerializerOptions IndentedJson = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static int List(CliArgs args)
    {
        ThemePackStore store = Store(args);
        IReadOnlyList<ThemePackInfo> infos = store.List();
        if (args.Has("--json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(infos.Select(i => new
            {
                i.Id, i.Name, i.Version, i.Author, i.Description,
                source = i.IsBuiltIn ? "built-in" : "user",
                i.Directory,
            }), IndentedJson));
            return 0;
        }

        if (infos.Count == 0)
        {
            Console.WriteLine("No theme packs installed.");
            return 0;
        }
        foreach (ThemePackInfo info in infos)
        {
            string source = info.IsBuiltIn ? "built-in" : "user";
            Console.WriteLine($"{info.Id,-16}  {info.Name}  v{info.Version}  [{source}]  {info.Directory}");
        }
        return 0;
    }

    private static int Show(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string token = RequirePackArg(args, store);
        ThemePack pack = ResolvePack(args, token, store);
        int totalSpecs = ThemeAssetPlanner.Enumerate(pack).Count;
        int present = totalSpecs - ThemeAssetPlanner.MissingOnDisk(pack).Count;
        if (args.Has("--json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                pack.Id, pack.Name, pack.Version, pack.Author, pack.Description,
                artStyle = pack.ArtStyle,
                summary = new
                {
                    dungeonThemes = pack.DungeonThemes.Count,
                    races = pack.Races.Count,
                    classes = pack.Classes.Count,
                    abilities = pack.Abilities.Count,
                    items = pack.Items.Count,
                    bosses = pack.Bosses.Count,
                    npcs = pack.Npcs.Count,
                    castles = pack.Castles.Count,
                    sideQuests = pack.SideQuests.Count,
                    assetsPresent = present,
                    assetsTotal = totalSpecs,
                },
            }, IndentedJson));
            return 0;
        }

        Console.WriteLine($"id:          {pack.Id}");
        Console.WriteLine($"name:        {pack.Name}");
        Console.WriteLine($"version:     {pack.Version}");
        Console.WriteLine($"author:      {pack.Author}");
        Console.WriteLine($"description: {pack.Description}");
        Console.WriteLine($"art style:   {pack.ArtStyle.Description}");
        Console.WriteLine($"prompt:      {pack.ArtStyle.Prefix}");
        Console.WriteLine($"negative:    {pack.ArtStyle.Negative}");
        Console.WriteLine($"root:        {pack.RootDir}");
        Console.WriteLine($"assets:      {present}/{totalSpecs} present");
        Console.WriteLine($"content:     {pack.DungeonThemes.Count} dungeon themes, {pack.Classes.Count} classes, {pack.Items.Count} items, {pack.Bosses.Count} bosses, {pack.Npcs.Count} NPCs, {pack.Castles.Count} castles, {pack.SideQuests.Count} side quests");
        return 0;
    }

    private static int Validate(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string token = RequirePackArg(args, store);
        ThemePack pack = ResolvePack(args, token, store);
        IReadOnlyList<ThemeAssetSpec> specs = ThemeAssetPlanner.Enumerate(pack);
        IReadOnlyList<string> missing = ThemeAssetPlanner.MissingOnDisk(pack, specs);
        bool strict = args.Has("--strict");
        if (args.Has("--json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                id = pack.Id, name = pack.Name, valid = true,
                assetsTotal = specs.Count, assetsMissing = missing.Count,
                missingAssets = missing,
            }, IndentedJson));
        }
        else
        {
            Console.WriteLine($"[themes] valid pack: {pack.Id} ({pack.Name}) — {specs.Count - missing.Count}/{specs.Count} assets present");
            if (missing.Count > 0)
            {
                Console.WriteLine($"[themes] missing assets ({missing.Count}):");
                foreach (string m in missing.Take(30))
                {
                    Console.WriteLine($"  - {m}");
                }
                if (missing.Count > 30) Console.WriteLine($"  ... and {missing.Count - 30} more");
                Console.WriteLine("[themes] run `generate <id>` to create missing assets (existing files are skipped).");
            }
        }

        if (strict && missing.Count > 0)
        {
            Console.Error.WriteLine("[themes] strict validation failed: missing assets.");
            return 1;
        }
        return 0;
    }

    private static int Assets(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string token = RequirePackArg(args, store);
        ThemePack pack = ResolvePack(args, token, store);
        IReadOnlyList<ThemeAssetSpec> all = ThemeAssetPlanner.Enumerate(pack);
        bool onlyMissing = args.Has("--missing");
        HashSet<string>? categories = SplitOpt(args, "--category");
        HashSet<string>? kinds = SplitOpt(args, "--kind");
        string? only = args.Opt("--only");

        var rows = new List<object>();
        foreach (ThemeAssetSpec spec in all)
        {
            bool exists = File.Exists(Path.Combine(pack.AssetsRoot, spec.Path.Replace('/', Path.DirectorySeparatorChar)));
            if (onlyMissing && exists) continue;
            if (categories is not null && !categories.Contains(spec.Category)) continue;
            if (kinds is not null && !kinds.Contains(spec.Kind)) continue;
            if (!string.IsNullOrEmpty(only) && !spec.Path.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;

            if (args.Has("--json"))
            {
                rows.Add(new
                {
                    spec.Kind, spec.Category, spec.Path, spec.Format, spec.Width, spec.Height,
                    spec.RequiresAlpha, spec.Subject, spec.Prompt, spec.DerivedFrom,
                    surface_role = spec.SurfaceRole,
                    present = exists,
                });
            }
            else
            {
                string size = spec.Format == "wav" ? "audio" : $"{spec.Width}x{spec.Height}";
                string alpha = spec.RequiresAlpha ? " alpha" : "";
                string derived = spec.DerivedFrom is not null ? $" (derived from {spec.DerivedFrom})" : "";
                Console.WriteLine($"{(exists ? "ok     " : "missing")}  {spec.Kind,-20} {size,-10}{alpha,-6} {spec.Path}{derived}");
            }
        }

        if (args.Has("--json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(rows, IndentedJson));
        }
        else
        {
            int present = all.Count(s => File.Exists(Path.Combine(pack.AssetsRoot, s.Path.Replace('/', Path.DirectorySeparatorChar))));
            Console.WriteLine($"[themes] {present}/{all.Count} required assets present");
        }
        return 0;
    }

    private static int Reindex(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string token = RequirePackArg(args, store);
        ThemePack pack = ResolvePack(args, token, store);
        WritePackIndexes(pack);
        Console.WriteLine($"[themes] wrote {Path.Combine(pack.RootDir, "asset-list.json")}");
        Console.WriteLine($"[themes] wrote {Path.Combine(pack.RootDir, "asset-manifest.json")}");
        return 0;
    }

    internal static void WritePackIndexes(ThemePack pack)
    {
        IReadOnlyList<ThemeAssetSpec> specs = ThemeAssetPlanner.Enumerate(pack);
        var listDoc = new
        {
            schema_version = 1,
            id = pack.Id,
            name = pack.Name,
            description = pack.Description,
            art_style = new
            {
                description = pack.ArtStyle.Description,
                prefix = pack.ArtStyle.Prefix,
                negative = pack.ArtStyle.Negative,
            },
            assets = specs.Select(s => new
            {
                kind = s.Kind,
                category = s.Category,
                path = s.Path,
                format = s.Format,
                width = s.Width,
                height = s.Height,
                requires_alpha = s.RequiresAlpha,
                derived_from = s.DerivedFrom,
                surface_role = s.SurfaceRole,
                subject = s.Subject,
                prompt = s.Prompt,
            }),
        };
        File.WriteAllText(
            Path.Combine(pack.RootDir, "asset-list.json"),
            JsonSerializer.Serialize(listDoc, IndentedJson) + "\n");

        var manifest = ThemeAssetPlanner.ToManifest(pack);
        var manifestOptions = new JsonSerializerOptions { WriteIndented = true };
        File.WriteAllText(
            Path.Combine(pack.RootDir, "asset-manifest.json"),
            JsonSerializer.Serialize(manifest, manifestOptions) + "\n");
    }

    private static async Task<int> Generate(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string token = RequirePackArg(args, store);
        ThemePack pack = ResolvePack(args, token, store);
        bool force = args.Has("--force");
        bool dryRun = args.Has("--dry-run");
        bool withAudio = args.Has("--with-audio");
        HashSet<string>? categories = SplitOpt(args, "--category");
        HashSet<string>? kinds = SplitOpt(args, "--kind");
        string? only = args.Opt("--only");
        int limit = 0;
        string? limitRaw = args.Opt("--limit");
        if (limitRaw is not null && (!int.TryParse(limitRaw, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit < 0))
        {
            throw new ArgumentException($"--limit must be a non-negative integer, got '{limitRaw}'.");
        }

        string endpoint = args.OptOrEnv("--endpoint", "LLMRPG_IMAGE_ENDPOINT", "http://localhost:1234/v1")!;
        // Qwen-image is only reliable for alpha-channel assets (portraits, cutouts,
        // decor, POI markers, borders). Opaque art (tilesets, backdrops, scenery)
        // routes to the krea2-sycl painter instead.
        string opaqueModel = args.OptOrEnv("--model", "LLMRPG_IMAGE_MODEL", "krea2-sycl")!;
        string alphaModel = args.OptOrEnv("--alpha-model", "LLMRPG_ALPHA_IMAGE_MODEL", "qwen-image")!;

        IReadOnlyList<ThemeAssetSpec> all = ThemeAssetPlanner.Enumerate(pack);
        int generated = 0, skipped = 0, failed = 0, planned = 0;
        var ledger = new AssetLedger(pack.RootDir, opaqueModel);
        using var opaqueClient = new ImageClient(endpoint, opaqueModel);
        using var alphaClient = new ImageClient(endpoint, alphaModel);

        Console.WriteLine($"[themes] generate {pack.Id}: endpoint={endpoint} opaque-model={opaqueModel} alpha-model={alphaModel} strategy={(force ? "overwrite-all" : "skip-existing")}");
        foreach (ThemeAssetSpec spec in all)
        {
            if (categories is not null && !categories.Contains(spec.Category)) continue;
            if (kinds is not null && !kinds.Contains(spec.Kind)) continue;
            if (!string.IsNullOrEmpty(only) && !spec.Path.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            if (spec.Format == "wav" && !withAudio)
            {
                continue; // audio slots are placeholder-silent unless --with-audio
            }

            if (limit > 0 && generated >= limit) break;

            string target = Path.Combine(pack.AssetsRoot, spec.Path.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(target) && !force)
            {
                Console.WriteLine($"[skip] {spec.Path} (exists)");
                skipped++;
                continue;
            }

            if (dryRun)
            {
                string derivedNote = spec.DerivedFrom is not null ? $", derived from {spec.DerivedFrom}" : "";
                string routeNote = spec.Format == "wav" || spec.DerivedFrom is not null
                    ? ""
                    : $", model={(spec.RequiresAlpha ? alphaModel : opaqueModel)}";
                Console.WriteLine($"[would-generate] {spec.Path} ({spec.Kind}, {spec.Width}x{spec.Height}{derivedNote}{routeNote})");
                planned++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var sw = Stopwatch.StartNew();
            try
            {
                if (spec.Format == "wav")
                {
                    byte[] wav = SilentWav.Create(seconds: 1);
                    await File.WriteAllBytesAsync(target, wav);
                    sw.Stop();
                    ledger.Record(spec, bytes: wav, elapsedSeconds: sw.Elapsed.TotalSeconds, model: opaqueModel, prompt: "");
                    Console.WriteLine($"[ok] {spec.Path} (silent wav, {sw.Elapsed.TotalSeconds:F1}s)");
                    generated++;
                    continue;
                }

                if (spec.DerivedFrom is not null)
                {
                    if (!ThemeAssetPlanner.TryGetCardBorderPiece(spec.Path, out CardBorderPiece? piece) || piece is null)
                    {
                        throw new InvalidOperationException(
                            $"No derived-crop definition for '{spec.Path}' (derived from '{spec.DerivedFrom}').");
                    }

                    string sourceTarget = Path.Combine(
                        pack.AssetsRoot, spec.DerivedFrom.Replace('/', Path.DirectorySeparatorChar));
                    if (!File.Exists(sourceTarget))
                    {
                        throw new FileNotFoundException(
                            $"Source asset '{spec.DerivedFrom}' is missing — generate the border image first.",
                            sourceTarget);
                    }

                    byte[] sourceBytes = await File.ReadAllBytesAsync(sourceTarget);
                    PngAssetProcessor.ValidateBorderSource(sourceBytes);
                    byte[] pieceBytes = PngAssetProcessor.SliceBorderPiece(sourceBytes, piece);
                    PngAssetStats pieceStats = PngAssetProcessor.Inspect(pieceBytes);
                    if (!pieceStats.AlphaChannel)
                    {
                        throw new AlphaValidationException(
                            $"derived piece '{spec.Path}' has no transparent alpha channel");
                    }
                    await File.WriteAllBytesAsync(target, pieceBytes);
                    sw.Stop();
                    ledger.RecordDerived(spec, pieceBytes, piece, sw.Elapsed.TotalSeconds, sourceAsset: spec.DerivedFrom, stats: pieceStats);
                    Console.WriteLine(
                        $"[ok] {spec.Path} (derived crop of {spec.DerivedFrom}, {pieceStats.Width}x{pieceStats.Height} {pieceStats.Mode}, {sw.Elapsed.TotalSeconds:F1}s)");
                    generated++;
                    continue;
                }

                string activeModel = spec.RequiresAlpha ? alphaModel : opaqueModel;
                ImageClient activeClient = spec.RequiresAlpha ? alphaClient : opaqueClient;

                if (spec.SurfaceRole is not null)
                {
                    // Surface materials are generated at 1024x1024 (the model's
                    // native range) and box-downsampled to the 512 spec size.
                    byte[] raw = await activeClient.GenerateAsync(
                        spec.Prompt,
                        "1024x1024",
                        CancellationToken.None);
                    (byte[] texturePng, PngAssetStats textureStats) = PngAssetProcessor.PrepareSurfaceTexture(raw, spec);
                    await File.WriteAllBytesAsync(target, texturePng);
                    sw.Stop();
                    ledger.Record(spec, texturePng, sw.Elapsed.TotalSeconds, activeModel, spec.Prompt, textureStats);
                    Console.WriteLine(
                        $"[ok] {spec.Path} ({spec.SurfaceRole} texture {textureStats.Width}x{textureStats.Height} {textureStats.Mode}, {sw.Elapsed.TotalSeconds:F1}s)");
                    generated++;
                    continue;
                }

                const int alphaAttempts = 3;
                int attempts = spec.RequiresAlpha ? alphaAttempts : 1;
                byte[]? png = null;
                PngAssetStats? stats = null;
                Exception? lastAlphaError = null;
                for (int attempt = 1; attempt <= attempts; attempt++)
                {
                    byte[] raw = await activeClient.GenerateAsync(
                        spec.Prompt,
                        $"{spec.Width}x{spec.Height}",
                        CancellationToken.None);
                    try
                    {
                        (png, stats) = PngAssetProcessor.PrepareForSave(raw, spec);
                        lastAlphaError = null;
                        break;
                    }
                    catch (AlphaValidationException ex)
                    {
                        lastAlphaError = ex;
                        Console.Error.WriteLine(
                            $"[retry {attempt}/{attempts}] {spec.Path}: {ex.Message}");
                    }
                }

                if (png is null)
                {
                    throw lastAlphaError ?? new InvalidOperationException($"No valid image generated for '{spec.Path}'.");
                }

                await File.WriteAllBytesAsync(target, png);
                sw.Stop();
                PngInfo? info = PngInfo.TryParse(png);
                ledger.Record(spec, png, sw.Elapsed.TotalSeconds, activeModel, spec.Prompt, stats);
                Console.WriteLine($"[ok] {spec.Path} ({(info is null ? "?" : $"{info.Width}x{info.Height} {info.Mode}")}, {sw.Elapsed.TotalSeconds:F1}s)");
                generated++;
            }
            catch (Exception ex)
            {
                sw.Stop();
                failed++;
                Console.Error.WriteLine($"[fail] {spec.Path}: {ex.Message} — continuing with the next asset");
            }
        }

        Console.WriteLine($"[themes] done: generated={generated} skipped={skipped} failed={failed} planned={planned}");
        return failed > 0 ? 1 : 0;
    }

    private static int Install(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string source = RequirePackArg(args, store);
        string target = store.Install(source, args.Has("--force"));
        Console.WriteLine($"[themes] installed to {target}");
        return 0;
    }

    private static int Uninstall(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string id = RequirePackArg(args, store);
        store.Uninstall(id);
        Console.WriteLine($"[themes] uninstalled '{id}' from {store.UserRoot}");
        return 0;
    }

    private static int Scaffold(CliArgs args)
    {
        ThemePackStore store = Store(args);
        string newId = RequirePackArg(args, store);
        string? name = args.Opt("--name");
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("scaffold requires --name <Display Name> (shown in the UI).");
        }
        string from = args.Opt("--from") ?? "high_fantasy";
        ThemePack source = store.Load(from);
        string sourceManifestPath = ThemePackLoader.ResolveManifestFile(source.RootDir);
        JsonNode manifest = JsonNode.Parse(File.ReadAllText(sourceManifestPath))
            ?? throw new InvalidOperationException($"Could not parse source manifest '{sourceManifestPath}'.");

        string outDir = args.Opt("--out") ?? Path.Combine(Environment.CurrentDirectory, newId);
        outDir = Path.GetFullPath(outDir);
        if (Directory.Exists(outDir) && Directory.EnumerateFileSystemEntries(outDir).Any() && !args.Has("--force"))
        {
            throw new InvalidOperationException($"Output directory '{outDir}' exists and is not empty (use --force to overwrite the manifest).");
        }
        Directory.CreateDirectory(outDir);

        manifest["id"] = newId;
        manifest["name"] = name;
        manifest["version"] = "0.1.0";
        manifest["author"] = args.Opt("--author") ?? Environment.UserName;
        manifest["description"] = args.Opt("--description")
            ?? $"A new theme pack scaffolded from '{from}'.";
        if (args.Opt("--art-style") is { } artStyle)
        {
            manifest["art_style"]!["description"] = artStyle;
        }

        File.WriteAllText(
            Path.Combine(outDir, "manifest.json"),
            manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");

        ThemePack created = ThemePackLoader.Load(outDir);
        WritePackIndexes(created);
        Console.WriteLine($"[themes] scaffolded '{created.Id}' ({created.Name}) at {outDir}");
        Console.WriteLine($"[themes] next: edit manifest.json, then run: llm-rpg-themes generate {outDir}");
        return 0;
    }

    private static int Where(CliArgs args)
    {
        ThemePackStore store = Store(args);
        Console.WriteLine($"built-in: {store.BuiltInRoot}");
        Console.WriteLine($"user:     {store.UserRoot}");
        return 0;
    }

    private static HashSet<string>? SplitOpt(CliArgs args, string option)
    {
        string? raw = args.Opt(option);
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
    }
}

internal sealed class ImageClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _endpoint;
    private readonly string _model;

    public ImageClient(string endpoint, string model)
    {
        _endpoint = endpoint.TrimEnd('/');
        _model = model;
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        string? key = Environment.GetEnvironmentVariable("LLMRPG_IMAGE_API_KEY");
        if (!string.IsNullOrWhiteSpace(key))
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }
    }

    public async Task<byte[]> GenerateAsync(
        string prompt,
        string size,
        CancellationToken ct)
    {
        string url = $"{_endpoint}/images/generations";
        using var body = new StringContent(JsonSerializer.Serialize(new
        {
            model = _model,
            prompt,
            n = 1,
            size,
        }), Encoding.UTF8, "application/json");
        HttpResponseMessage resp = await _http.PostAsync(url, body, ct);

        using (resp)
        {
            string text = await resp.Content.ReadAsStringAsync(ct);
            if (!resp.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}: {Truncate(text, 400)}");
            }

            return await ParseResponseAsync(text, ct);
        }
    }

    private async Task<byte[]> ParseResponseAsync(string text, CancellationToken ct)
    {
        using JsonDocument doc = JsonDocument.Parse(text);
        if (!doc.RootElement.TryGetProperty("data", out JsonElement data)
            || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0)
        {
            throw new InvalidOperationException($"Image API returned no data array: {Truncate(text, 300)}");
        }
        JsonElement first = data[0];
        if (first.TryGetProperty("b64_json", out JsonElement b64) && b64.ValueKind == JsonValueKind.String)
        {
            return Convert.FromBase64String(b64.GetString()!);
        }
        if (first.TryGetProperty("url", out JsonElement imageUrl) && imageUrl.ValueKind == JsonValueKind.String)
        {
            string? u = imageUrl.GetString();
            if (!string.IsNullOrWhiteSpace(u))
            {
                if (u.StartsWith("data:", StringComparison.Ordinal))
                {
                    int comma = u.IndexOf(',');
                    if (comma > 0) return Convert.FromBase64String(u[(comma + 1)..]);
                }
                if (Uri.TryCreate(u, UriKind.Absolute, out Uri? uri))
                {
                    return await _http.GetByteArrayAsync(uri, ct);
                }
            }
        }
        throw new InvalidOperationException($"Image API response has neither b64_json nor url: {Truncate(text, 300)}");
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    public void Dispose() => _http.Dispose();
}

internal static class SilentWav
{
    public static byte[] Create(int seconds = 1, int sampleRate = 44100)
    {
        const short channels = 1;
        const short bitsPerSample = 16;
        int byteRate = sampleRate * channels * bitsPerSample / 8;
        int dataLength = sampleRate * seconds * channels * bitsPerSample / 8;
        using var ms = new MemoryStream(44 + dataLength);
        using var w = new BinaryWriter(ms, Encoding.ASCII, leaveOpen: true);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + dataLength);
        w.Write(Encoding.ASCII.GetBytes("WAVE"));
        w.Write(Encoding.ASCII.GetBytes("fmt "));
        w.Write(16);
        w.Write((short)1); // PCM
        w.Write(channels);
        w.Write(sampleRate);
        w.Write(byteRate);
        w.Write((short)(channels * bitsPerSample / 8));
        w.Write(bitsPerSample);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(dataLength);
        w.Write(new byte[dataLength]); // silence
        w.Flush();
        return ms.ToArray();
    }
}

internal sealed record PngInfo(int Width, int Height, byte ColorType, string Mode)
{
    public static PngInfo? TryParse(byte[] bytes)
    {
        if (bytes.Length < 26) return null;
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (!bytes.AsSpan(0, 8).SequenceEqual(sig)) return null;
        int width = (bytes[16] << 24) | (bytes[17] << 16) | (bytes[18] << 8) | bytes[19];
        int height = (bytes[20] << 24) | (bytes[21] << 16) | (bytes[22] << 8) | bytes[23];
        byte colorType = bytes[25];
        string mode = colorType switch
        {
            0 => "Gray",
            2 => "RGB",
            3 => "Indexed",
            4 => "GrayAlpha",
            6 => "RGBA",
            _ => $"ColorType{colorType}",
        };
        return new PngInfo(width, height, colorType, mode);
    }
}

internal sealed class AssetLedger
{
    private readonly string _ledgerPath;
    private readonly JsonObject _root;
    private readonly JsonArray _assets;
    private readonly string _defaultModel;

    public AssetLedger(string packRoot, string defaultModel)
    {
        _ledgerPath = Path.Combine(packRoot, "generated-assets.json");
        _defaultModel = defaultModel;
        if (File.Exists(_ledgerPath))
        {
            _root = JsonNode.Parse(File.ReadAllText(_ledgerPath)) as JsonObject ?? new JsonObject();
        }
        else
        {
            _root = new JsonObject();
        }
        _root["version"] ??= 1;
        _root["model"] ??= defaultModel;
        _root["model_description"] ??= defaultModel;
        _assets = _root["assets"] as JsonArray ?? [];
        _root["assets"] = _assets;
    }

    public void Record(
        ThemeAssetSpec spec,
        byte[] bytes,
        double elapsedSeconds,
        string model,
        string prompt,
        PngAssetStats? stats = null)
    {
        var entry = new JsonObject
        {
            ["path"] = spec.Path,
            ["kind"] = spec.Kind,
            ["model"] = model,
            ["model_description"] = model,
            ["prompt"] = prompt,
            ["requested_size"] = $"{spec.Width}x{spec.Height}",
            ["format"] = spec.Format.ToUpperInvariant(),
            ["generated_at"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["elapsed_seconds"] = Math.Round(elapsedSeconds, 1),
            ["source_command"] = "llm-rpg-themes generate",
            ["result"] = "ok",
        };
        if (spec.SurfaceRole is not null)
        {
            entry["surface_role"] = spec.SurfaceRole;
        }
        if (spec.Format == "png")
        {
            if (stats is not null)
            {
                WritePngStats(entry, stats);
            }
            else
            {
                PngInfo? info = PngInfo.TryParse(bytes);
                if (info is not null)
                {
                    entry["width"] = info.Width;
                    entry["height"] = info.Height;
                    entry["mode"] = info.Mode;
                    entry["alpha_channel"] = info.ColorType is 4 or 6;
                }
            }
        }
        else
        {
            entry["width"] = 0;
            entry["height"] = 0;
            entry["mode"] = "SilentMono16";
            entry["alpha_channel"] = false;
        }

        Upsert(entry);
    }

    public void RecordDerived(
        ThemeAssetSpec spec,
        byte[] bytes,
        CardBorderPiece piece,
        double elapsedSeconds,
        string sourceAsset,
        PngAssetStats stats)
    {
        var entry = new JsonObject
        {
            ["path"] = spec.Path,
            ["kind"] = spec.Kind,
            ["piece_role"] = piece.Role,
            ["model"] = "derived-crop",
            ["model_description"] = $"deterministic crop of {sourceAsset}",
            ["source_asset"] = sourceAsset,
            ["source_rect"] = new JsonArray(piece.X, piece.Y, piece.X + piece.Width, piece.Y + piece.Height),
            ["requested_size"] = $"{spec.Width}x{spec.Height}",
            ["format"] = "PNG",
            ["generated_at"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["elapsed_seconds"] = Math.Round(elapsedSeconds, 1),
            ["source_command"] = "llm-rpg-themes generate",
            ["result"] = "ok",
        };
        WritePngStats(entry, stats);
        Upsert(entry);
    }

    private static void WritePngStats(JsonObject entry, PngAssetStats stats)
    {
        entry["width"] = stats.Width;
        entry["height"] = stats.Height;
        entry["mode"] = stats.Mode;
        entry["alpha_channel"] = stats.AlphaChannel;
        entry["alpha_extrema"] = new JsonArray(stats.AlphaMin, stats.AlphaMax);
        entry["transparent_fraction"] = Math.Round(stats.TransparentFraction, 4);
    }

    private void Upsert(JsonObject entry)
    {
        string? path = entry["path"]?.GetValue<string>();
        JsonObject? existing = null;
        foreach (JsonNode? node in _assets)
        {
            if (node is JsonObject obj && obj["path"]?.GetValue<string>() == path)
            {
                existing = obj;
                break;
            }
        }

        if (existing is not null)
        {
            int idx = _assets.IndexOf(existing);
            _assets[idx] = entry;
        }
        else
        {
            _assets.Add(entry);
        }

        File.WriteAllText(_ledgerPath, _root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }
}
