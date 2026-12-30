using System.Text;
using LLama.Abstractions;
using LLama.Common;

namespace LlmRpg.Inference;

/// <summary>
/// Renders Google Gemma 4's text chat protocol for the in-process backend
/// (mainline llama.cpp + Gemma 4 E2B GGUF). Mirrors the GGUF's canonical
/// template with thinking disabled (no <c>&lt;|think|&gt;</c> system tag):
/// <list type="bullet">
/// <item>per message: <c>&lt;|turn&gt;{role}\n{content}&lt;turn|&gt;\n</c>
/// (assistant role is rendered as <c>model</c>; system as <c>system</c>)</item>
/// <item>generation tail: <c>&lt;|turn&gt;model\n</c></item>
/// </list>
/// LLamaSharp adds the BOS token automatically, so it is not emitted here.
/// </summary>
public sealed class Gemma4ChatTransform : IHistoryTransform
{
    /// <summary>Generation-prompt tail.</summary>
    public const string GenerationTail = "<|turn>model\n";

    public string HistoryToText(ChatHistory history)
    {
        var sb = new StringBuilder();
        foreach (var message in history.Messages)
        {
            string role = message.AuthorRole == AuthorRole.Assistant
                ? "model"
                : message.AuthorRole.ToString().ToLowerInvariant();
            sb.Append("<|turn>").Append(role).Append('\n')
              .Append(message.Content).Append("<turn|>\n");
        }
        sb.Append(GenerationTail);
        return sb.ToString();
    }

    public ChatHistory TextToHistory(AuthorRole role, string text)
        => new([new ChatHistory.Message(role, text)]);

    public IHistoryTransform Clone() => new Gemma4ChatTransform();
}
