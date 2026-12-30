using System.Text;
using LLama.Abstractions;
using LLama.Common;

namespace LlmRpg.Inference;

/// <summary>
/// Renders Raon-1 nano's text-only ChatML protocol for the in-process backend,
/// matching the GGUF jinja template byte-for-byte (verified against a Python
/// jinja2 render — session1.md §11.3).
/// </summary>
/// <remarks>
/// The KRAFTON fork's native <c>llama_chat_apply_template</c> has no jinja
/// parser: it detects built-in templates by substring, so Raon's jinja
/// template falls back to built-in ChatML — missing the <c>&lt;think&gt;\n</c>
/// generation-prompt suffix (33 vs 35 tokens). LLamaSharp's
/// <c>PromptTemplateTransformer</c> therefore renders the wrong prompt, and
/// <c>DefaultHistoryTransform</c> (plain "User:/Assistant:" text) degenerates
/// into fabricated dialogues. This transform renders the protocol directly:
/// <list type="bullet">
/// <item>per message: <c>&lt;|im_start|&gt;{role}\n{content}&lt;|im_end|&gt;\n</c></item>
/// <item>generation tail (thinking enabled — model card: "designed for
/// thinking mode; disabling it is not recommended"):
/// <c>&lt;|im_start|&gt;assistant\n&lt;think&gt;\n</c></item>
/// </list>
/// Not used by the sidecar backend (llama-server renders the real jinja
/// template itself, <c>use_jinja</c> defaults to true in the fork).
/// </remarks>
public sealed class RaonChatTransform : IHistoryTransform
{
    /// <summary>Generation-prompt tail with thinking enabled.</summary>
    public const string GenerationTailThinking = "<|im_start|>assistant\n<think>\n";

    /// <summary>Generation-prompt tail with thinking disabled (template's
    /// closed-think branch). Kept for a future no-think mode; the model card
    /// does not recommend disabling thinking.</summary>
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