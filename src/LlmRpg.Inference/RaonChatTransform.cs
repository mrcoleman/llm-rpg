using System.Text;
using LLama.Abstractions;
using LLama.Common;

namespace LlmRpg.Inference;

/// <summary>
/// Raon-1 nano ChatML for the in-process backend, rendered directly because
/// the fork's native template code has no jinja parser and falls back to
/// built-in ChatML, missing the <c>&lt;think&gt;</c> generation tail.
/// Per message: <c>&lt;|im_start|&gt;{role}\n{content}&lt;|im_end|&gt;\n</c>.
/// Not used by the sidecar, which renders the jinja template itself.
/// </summary>
public sealed class RaonChatTransform : IHistoryTransform
{
    /// <summary>Generation-prompt tail with thinking enabled.</summary>
    public const string GenerationTailThinking = "<|im_start|>assistant\n<think>\n";

    /// <summary>Generation-prompt tail with thinking disabled (not recommended by the model card).</summary>
    public const string GenerationTailNoThinking = "<|im_start|>assistant\n<think></think>\n\n";

    private readonly bool _enableThinking;

    public RaonChatTransform(bool enableThinking = true)
    {
        _enableThinking = enableThinking;
    }

    public string HistoryToText(ChatHistory history)
    {
        var sb = new StringBuilder();
        foreach (var message in history.Messages)
        {
            var role = message.AuthorRole.ToString().ToLowerInvariant();
            sb.Append("<|im_start|>").Append(role).Append('\n')
              .Append(message.Content).Append("<|im_end|>\n");
        }
        sb.Append(_enableThinking ? GenerationTailThinking : GenerationTailNoThinking);
        return sb.ToString();
    }

    public ChatHistory TextToHistory(AuthorRole role, string text)
        => new([new ChatHistory.Message(role, text)]);

    public IHistoryTransform Clone() => new RaonChatTransform(_enableThinking);
}