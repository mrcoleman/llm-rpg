using System.Text;
using LLama.Abstractions;
using LLama.Common;

namespace LlmRpg.Inference;

/// <summary>
/// Qwen 3.x/3.5 ChatML with thinking disabled: each message is
/// <c>&lt;|im_start|&gt;{role}\n{content}&lt;|im_end|&gt;\n</c>, followed by a
/// closed empty think block as the generation tail. Qwen 3.5 declares no BOS
/// token, matching llama.cpp tokenization.
/// </summary>
public sealed class QwenChatTransform : IHistoryTransform
{
    private const string ImStart = "\u003c|im_start|\u003e";
    private const string ImEnd = "\u003c|im_end|\u003e";
    private const string ThinkOpen = "\u003cthink\u003e";
    private const string ThinkClose = "\u003c/think\u003e";

    /// <summary>Generation prompt, thinking disabled (closed empty think block).</summary>
    public const string GenerationTailNoThinking =
        ImStart + "assistant\n" + ThinkOpen + "\n\n" + ThinkClose + "\n\n";

    /// <summary>Generation prompt, thinking enabled (unused; default is no-think).</summary>
    public const string GenerationTailThinking =
        ImStart + "assistant\n" + ThinkOpen + "\n";

    public string HistoryToText(ChatHistory history)
    {
        var sb = new StringBuilder();
        foreach (var message in history.Messages)
        {
            string role = message.AuthorRole switch
            {
                AuthorRole.Assistant => "assistant",
                AuthorRole.System => "system",
                _ => message.AuthorRole.ToString().ToLowerInvariant(),
            };
            sb.Append(ImStart).Append(role).Append('\n')
              .Append(message.Content).Append(ImEnd).Append('\n');
        }
        sb.Append(GenerationTailNoThinking);
        return sb.ToString();
    }

    public ChatHistory TextToHistory(AuthorRole role, string text)
        => new([new ChatHistory.Message(role, text)]);

    public IHistoryTransform Clone() => new QwenChatTransform();
}
