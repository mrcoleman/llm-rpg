namespace LlmRpg.Inference;

/// <summary>
/// Cleans a raw Gemma 4 in-process stream (decoded with special tokens
/// visible) down to the spoken/action-payload answer: drops any
/// <c>&lt;|channel&gt;thought ... &lt;channel|&gt;</c> block and strips the
/// model's turn/control tokens.
/// </summary>
internal static class Gemma4Output
{
    private static readonly string[] ControlTokens =
    [
        "<turn|>", "<|turn>", "<bos>", "<eos>",
        "<|channel>", "<channel|>", "<|think|>",
        "<|tool>", "<tool|>", "<|tool_call>", "<tool_call|>",
        "<|tool_response>", "<tool_response|>",
    ];

    public static string Clean(string raw)
    {
        string s = raw;

        // Drop any thought-channel blocks (the template disables thinking,
        // but a model may still open the channel).
        const string channelOpen = "<|channel>thought";
        const string channelClose = "<channel|>";
        while (true)
        {
            int start = s.IndexOf(channelOpen, StringComparison.Ordinal);
            if (start < 0)
            {
                break;
            }

            int close = s.IndexOf(channelClose, start + channelOpen.Length, StringComparison.Ordinal);
            s = close < 0
                ? s[..start]
                : s[..start] + s[(close + channelClose.Length)..];
        }

        foreach (string token in ControlTokens)
        {
            s = s.Replace(token, "", StringComparison.Ordinal);
        }

        return s.Trim();
    }
}
