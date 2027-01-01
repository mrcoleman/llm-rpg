namespace LlmRpg.Inference;

/// <summary>
/// Chat-protocol family of a loaded GGUF model. Each family renders a
/// different prompt history and needs different output cleaning:
/// <list type="bullet">
/// <item><see cref="Raon"/> — ChatML with thinking forced on
/// (<see cref="RaonChatTransform"/> + <see cref="ThinkStripper"/>).</item>
/// <item><see cref="Gemma4"/> — turn protocol, thinking disabled
/// (<see cref="Gemma4ChatTransform"/> + <see cref="NoThinkOutput"/>).</item>
/// <item><see cref="Qwen"/> — ChatML, thinking disabled
/// (<see cref="QwenChatTransform"/> + <see cref="NoThinkOutput"/>).</item>
/// </list>
/// </summary>
public enum ModelChatFamily
{
    /// <summary>Raon-1 nano (legacy ChatML thinking model).</summary>
    Raon,

    /// <summary>Gemma 4 (E2B/E4B).</summary>
    Gemma4,

    /// <summary>Qwen 3.x / 3.5 (ChatML; no-think generation tail).</summary>
    Qwen,
}

/// <summary>
/// Resolves the <see cref="ModelChatFamily"/> from GGUF metadata
/// (preferred), filename fallback. Shared by the backend and the Game-side
/// option/grammar builder.
/// </summary>
public static class ModelChatFamilies
{
    /// <summary>Filename-based detection, used before the model is loaded.</summary>
    public static ModelChatFamily DetectFromPath(string? modelPath)
    {
        string fileName = Path.GetFileName(modelPath ?? string.Empty);
        if (fileName.Contains("gemma", StringComparison.OrdinalIgnoreCase))
        {
            return ModelChatFamily.Gemma4;
        }

        if (fileName.Contains("qwen", StringComparison.OrdinalIgnoreCase))
        {
            return ModelChatFamily.Qwen;
        }

        return ModelChatFamily.Raon;
    }

    /// <summary>
    /// Metadata-first detection: <c>general.architecture</c> and
    /// <c>general.name</c> from the loaded model, then filename fallback.
    /// </summary>
    public static ModelChatFamily Detect(
        string? modelPath,
        IReadOnlyDictionary<string, string>? metadata)
    {
        if (metadata is not null)
        {
            metadata.TryGetValue("general.architecture", out string? architecture);
            metadata.TryGetValue("general.name", out string? name);
            string probe = $"{architecture} {name}";

            if (probe.Contains("gemma", StringComparison.OrdinalIgnoreCase))
            {
                return ModelChatFamily.Gemma4;
            }

            if (probe.Contains("qwen", StringComparison.OrdinalIgnoreCase))
            {
                return ModelChatFamily.Qwen;
            }

            if (probe.Contains("raon", StringComparison.OrdinalIgnoreCase))
            {
                return ModelChatFamily.Raon;
            }
        }

        return DetectFromPath(modelPath);
    }

    /// <summary>
    /// True when the family's prompt ends inside an open thinking block
    /// (Raon). No-think families close the block up front, so their stream
    /// is answer text and think-aware grammar variants must not be used.
    /// </summary>
    public static bool SupportsThinking(ModelChatFamily family) =>
        family == ModelChatFamily.Raon;

    /// <summary>True when the family uses the no-think grammar variants.</summary>
    public static bool UsesNoThinkProtocol(ModelChatFamily family) =>
        !SupportsThinking(family);
}
