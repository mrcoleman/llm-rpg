using System.IO.Compression;

namespace LlmRpg.Core.Themes;

public record ThemePackInfo(
    string Id,
    string Name,
    string Version,
    string Author,
    string Description,
    string Directory,
    string AssetsRoot,
    bool IsBuiltIn);

/// <summary>Discovers, loads, and installs packs from built-in <c>themes/</c> and user <c>&lt;save-root&gt;/themes/</c> (<c>LLMRPG_THEMES_DIR</c> override); user packs win id collisions.</summary>
public sealed class ThemePackStore
{
    private const string ThemesDirName = "themes";
    private const string ThemeFileName = ThemePackLoader.ThemeFileName;

    private static bool HasManifestFile(string dir) =>
        ThemePackLoader.ResolveManifestFile(dir).Length > 0;

    public string? BuiltInRoot { get; }
    public string? UserRoot { get; }

    public ThemePackStore(string? builtInRoot, string? userRoot)
    {
        BuiltInRoot = string.IsNullOrWhiteSpace(builtInRoot) ? null : Path.GetFullPath(builtInRoot);
        UserRoot = string.IsNullOrWhiteSpace(userRoot) ? null : Path.GetFullPath(userRoot);
    }

    public static ThemePackStore Default(string? saveRootOverride = null) =>
        new(ResolveDefaultBuiltInRoot(), ResolveUserRoot(saveRootOverride));

    /// <summary>Resolves user themes root: <c>LLMRPG_THEMES_DIR</c>, else <c>&lt;dataRoot&gt;/themes</c>, else XDG save-root <c>themes/</c>; null when unresolvable.</summary>
    public static string? ResolveUserRoot(string? dataRootOverride = null)
    {
        string? envDir = Environment.GetEnvironmentVariable("LLMRPG_THEMES_DIR");
        if (!string.IsNullOrWhiteSpace(envDir))
        {
            return Path.Combine(Path.GetFullPath(envDir));
        }

        if (!string.IsNullOrWhiteSpace(dataRootOverride))
        {
            return Path.Combine(Path.GetFullPath(dataRootOverride), ThemesDirName);
        }

        string? xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrEmpty(xdg))
        {
            return Path.Combine(xdg, "llm-rpg", ThemesDirName);
        }

        string? home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrEmpty(home))
        {
            return Path.Combine(home, ".local", "share", "llm-rpg", ThemesDirName);
        }

        // Explorer-launched Windows shells set neither XDG_DATA_HOME nor HOME.
        if (OperatingSystem.IsWindows())
        {
            string localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
            {
                return Path.Combine(localAppData, "llm-rpg", ThemesDirName);
            }
        }

        return null;
    }

    /// <summary>Finds the built-in themes root: beside the binary first, then walking up from the binary and cwd for a repo <c>themes/</c> with pack dirs.</summary>
    public static string ResolveDefaultBuiltInRoot()
    {
        string? envDir = Environment.GetEnvironmentVariable("LLMRPG_BUILTIN_THEMES_DIR");
        if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
        {
            return Path.GetFullPath(envDir);
        }

        string beside = Path.Combine(AppContext.BaseDirectory, ThemesDirName);
        if (Directory.Exists(beside) && HasThemeSubdir(beside))
        {
            return Path.GetFullPath(beside);
        }

        foreach (string start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            DirectoryInfo? dir = new(start);
            while (dir is not null)
            {
                string candidate = Path.Combine(dir.FullName, ThemesDirName);
                if (Directory.Exists(candidate) && HasThemeSubdir(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }
        }

        return Path.GetFullPath(beside);
    }

    private static bool HasThemeSubdir(string themesRoot) =>
        Directory.EnumerateDirectories(themesRoot)
            .Any(HasManifestFile);

    /// <summary>Valid installed packs (user overrides built-in by id), ordered by id. Invalid packs are skipped; use <see cref="Validate"/> or <see cref="Load(string)"/> for diagnostics.</summary>
    public IReadOnlyList<ThemePackInfo> List()
    {
        var byId = new Dictionary<string, ThemePackInfo>(StringComparer.Ordinal);
        ScanRoot(BuiltInRoot, isBuiltIn: true, byId);
        ScanRoot(UserRoot, isBuiltIn: false, byId);
        return byId.Values.OrderBy(i => i.Id, StringComparer.Ordinal).ToArray();
    }

    private void ScanRoot(string? root, bool isBuiltIn, Dictionary<string, ThemePackInfo> byId)
    {
        if (root is null || !Directory.Exists(root))
        {
            return;
        }

        foreach (string dir in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
        {
            if (!HasManifestFile(dir))
            {
                continue;
            }

            try
            {
                ThemePack pack = ThemePackLoader.Load(dir);
                byId[pack.Id] = new ThemePackInfo(
                    pack.Id, pack.Name, pack.Version, pack.Author, pack.Description,
                    pack.RootDir, pack.AssetsRoot, isBuiltIn);
            }
            catch (Exception)
            {
            }
        }
    }

    public string? FindPackDirectory(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains('/') || id.Contains('\\') || id.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        foreach (string? root in new[] { UserRoot, BuiltInRoot })
        {
            if (root is null) continue;
            string candidate = Path.Combine(root, id);
            if (Directory.Exists(candidate) && HasManifestFile(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return null;
    }

    public ThemePack Load(string id)
    {
        string? dir = FindPackDirectory(id)
            ?? throw new KeyNotFoundException($"Theme pack '{id}' is not installed.");
        return ThemePackLoader.Load(dir);
    }

    public bool TryLoad(string idOrPath, out ThemePack? pack, out string? error)
    {
        try
        {
            pack = Directory.Exists(idOrPath) || File.Exists(idOrPath)
                ? ThemePackLoader.Load(idOrPath)
                : Load(idOrPath);
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            pack = null;
            error = ex.Message;
            return false;
        }
    }

    public ThemePack LoadDefault() => Load("high_fantasy");
    public ThemePack Validate(string idOrPath) =>
        Directory.Exists(idOrPath) || File.Exists(idOrPath)
            ? ThemePackLoader.Load(idOrPath)
            : Load(idOrPath);

    /// <summary>Installs a directory or .zip into the user themes root; validates first and refuses overwrite unless <paramref name="force"/>.</summary>
    public string Install(string sourcePath, bool force = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        string userRoot = UserRoot ?? throw new InvalidOperationException(
            "Cannot resolve the user themes directory (set HOME or XDG_DATA_HOME, or LLMRPG_THEMES_DIR).");
        string source = Path.GetFullPath(sourcePath);
        if (!Directory.Exists(source) && !File.Exists(source))
        {
            throw new FileNotFoundException($"Theme pack source not found: '{source}'.", source);
        }

        Directory.CreateDirectory(userRoot);
        string tempDir = Path.Combine(userRoot, $".install-{Guid.NewGuid():N}");
        try
        {
            string packDir;
            if (Directory.Exists(source))
            {
                packDir = source;
            }
            else if (source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(tempDir);
                ZipFile.ExtractToDirectory(source, tempDir, overwriteFiles: true);
                packDir = FindThemeRoot(tempDir)
                    ?? throw new ArgumentException($"Zip '{source}' does not contain a manifest.json.", nameof(sourcePath));
            }
            else
            {
                throw new ArgumentException(
                    $"Theme pack source '{source}' must be a pack directory or .zip archive.", nameof(sourcePath));
            }

            ThemePack pack = ThemePackLoader.Load(packDir);
            string target = Path.Combine(userRoot, pack.Id);
            if (Directory.Exists(target))
            {
                if (!force)
                {
                    throw new InvalidOperationException(
                        $"Theme pack '{pack.Id}' is already installed at '{target}' (use --force to overwrite).");
                }

                Directory.Delete(target, recursive: true);
            }

            string staging = Path.Combine(userRoot, $".stage-{Guid.NewGuid():N}");
            CopyDirectory(packDir, staging);
            Directory.Move(staging, target);
            return target;
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { /* best effort */ }
            }
        }
    }

    private static string? FindThemeRoot(string dir)
    {
        if (HasManifestFile(dir)) return dir;
        string[] children = Directory.GetDirectories(dir);
        foreach (string child in children)
        {
            if (HasManifestFile(child)) return child;
        }
        return null;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (string file in Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
        foreach (string dir in Directory.EnumerateDirectories(source))
        {
            CopyDirectory(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    /// <summary>Removes a user-installed pack; built-in and missing packs throw.</summary>
    public void Uninstall(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        string userRoot = UserRoot ?? throw new InvalidOperationException(
            "Cannot resolve the user themes directory (set HOME or XDG_DATA_HOME, or LLMRPG_THEMES_DIR).");
        string target = Path.Combine(userRoot, id);
        if (!Directory.Exists(target) || !HasManifestFile(target))
        {
            string? builtIn = BuiltInRoot is null ? null : Path.Combine(BuiltInRoot, id);
            if (builtIn is not null && Directory.Exists(builtIn) && HasManifestFile(builtIn))
            {
                throw new InvalidOperationException(
                    $"Theme pack '{id}' is built-in and cannot be uninstalled (install a user copy to override it).");
            }
            throw new KeyNotFoundException($"Theme pack '{id}' is not installed in the user themes directory.");
        }
        Directory.Delete(target, recursive: true);
    }
}

/// <summary>Active pack for the current async flow (<see cref="AsyncLocal{T}"/>), so background tasks keep the pack selected when started; unset falls back to the default pack.</summary>
public static class ThemePackRegistry
{
    private static readonly AsyncLocal<ThemePack?> CurrentSlot = new();
    private static readonly Lazy<ThemePack> DefaultPack = new(() =>
    {
        ThemePackStore store = ThemePackStore.Default();
        return store.LoadDefault();
    }, LazyThreadSafetyMode.ExecutionAndPublication);

    public static ThemePack Current => CurrentSlot.Value ?? DefaultPack.Value;

    public static ThemePack Default => DefaultPack.Value;

    public static bool HasOverride => CurrentSlot.Value is not null;

    public static void Set(ThemePack? pack) => CurrentSlot.Value = pack;

    public static IDisposable Use(ThemePack? pack)
    {
        ThemePack? previous = CurrentSlot.Value;
        CurrentSlot.Value = pack;
        return new Scope(previous);
    }

    private sealed class Scope(ThemePack? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            CurrentSlot.Value = previous;
        }
    }
}
