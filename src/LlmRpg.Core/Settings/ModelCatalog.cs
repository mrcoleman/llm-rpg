namespace LlmRpg.Core.Settings;

/// <summary>Discovers and resolves campaign-generation GGUF models under <c>&lt;save-root&gt;/models</c>.</summary>
public static class ModelCatalog
{
    public const string ModelsDirectoryName = "models";

    /// <summary>Preferred default model file, when present.</summary>
    public const string DefaultGemmaFile = "gemma-4-E2B_q4_0-it.gguf";

    /// <summary>Fallback model file, when Gemma is absent.</summary>
    public const string LegacyRaonFile = "raon-1-nano-Q4_K_M.gguf";

    public static string ModelsDirectory(string root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (string.IsNullOrWhiteSpace(root))
        {
            throw new ArgumentException("The save root must not be blank.", nameof(root));
        }

        return Path.Combine(root, ModelsDirectoryName);
    }

    /// <summary>Lists <c>.gguf</c> files directly inside the directory, sorted case-insensitively. A missing or unreadable directory returns an empty list (never throws).</summary>
    public static IReadOnlyList<string> ListGgufFiles(string modelsDirectory)
    {
        if (string.IsNullOrWhiteSpace(modelsDirectory))
        {
            return [];
        }

        try
        {
            if (!Directory.Exists(modelsDirectory))
            {
                return [];
            }

            return Directory.EnumerateFiles(modelsDirectory, "*", SearchOption.TopDirectoryOnly)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrEmpty(name)
                    && name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
                .Select(name => name!)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or ArgumentException
            or NotSupportedException)
        {
            return [];
        }
    }

    /// <summary>Returns null when blank, not a bare <c>.gguf</c> file name, or containing path separators.</summary>
    public static string? NormalizeFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        string trimmed = fileName.Trim();
        if (trimmed.Contains('/') || trimmed.Contains('\\')
            || !trimmed.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }

    /// <summary>Picks the starting model: persisted selection if present, else Gemma, else Raon, else the first listed file; null when no files are available.</summary>
    public static string? DefaultSelection(IReadOnlyList<string> files, string? configured = null)
    {
        ArgumentNullException.ThrowIfNull(files);

        string? normalized = NormalizeFileName(configured);
        if (normalized is not null)
        {
            string? match = files.FirstOrDefault(file =>
                string.Equals(file, normalized, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                return match;
            }
        }

        string? gemma = files.FirstOrDefault(file =>
            string.Equals(file, DefaultGemmaFile, StringComparison.OrdinalIgnoreCase));
        if (gemma is not null)
        {
            return gemma;
        }

        string? raon = files.FirstOrDefault(file =>
            string.Equals(file, LegacyRaonFile, StringComparison.OrdinalIgnoreCase));
        return raon ?? files.FirstOrDefault();
    }

    /// <summary>Resolves the model path: the selected file if it exists, else Gemma if present, else the Raon path.</summary>
    public static string ResolvePath(string modelsDirectory, string? selectedFile = null)
    {
        ArgumentNullException.ThrowIfNull(modelsDirectory);

        string? normalized = NormalizeFileName(selectedFile);
        if (normalized is not null)
        {
            string selectedPath = Path.Combine(modelsDirectory, normalized);
            if (File.Exists(selectedPath))
            {
                return selectedPath;
            }
        }

        string gemma = Path.Combine(modelsDirectory, DefaultGemmaFile);
        if (File.Exists(gemma))
        {
            return gemma;
        }

        return Path.Combine(modelsDirectory, LegacyRaonFile);
    }
}
