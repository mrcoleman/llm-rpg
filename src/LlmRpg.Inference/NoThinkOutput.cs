namespace LlmRpg.Inference;

/// <summary>Cleans a raw no-think stream (special tokens visible) to the
/// answer payload: drops thought blocks and strips control tokens.</summary>
public static class NoThinkOutput
{
    private const string ThinkOpen = "\u003cthink\u003e";
    private const string ThinkClose = "\u003c/think\u003e";
    private const string ChannelThoughtOpen = "\u003c|channel\u003ethought";
    private const string ChannelClose = "\u003cchannel|\u003e";

    private static readonly string[] ControlTokens =
    [
        // Gemma 4 turn / channel / tool tokens.
        "\u003cturn|\u003e",
        "\u003c|turn\u003e",
        "\u003cbos\u003e",
        "\u003ceos\u003e",
        "\u003c|channel\u003e",
        "\u003cchannel|\u003e",
        "\u003c|think|\u003e",
        "\u003c|tool\u003e",
        "\u003ctool|\u003e",
        "\u003c|tool_call\u003e",
        "\u003ctool_call|\u003e",
        "\u003c|tool_response\u003e",
        "\u003ctool_response|\u003e",
        // Qwen 3.5 ChatML / multimodal / tool control tokens.
        "\u003c|im_start|\u003e",
        "\u003c|im_end|\u003e",
        "\u003c|endoftext|\u003e",
        "\u003c|end_of_text|\u003e",
        "\u003ctool_call\u003e",
        "\u003c/tool_call\u003e",
        "\u003ctool_response\u003e",
        "\u003c/tool_response\u003e",
        "\u003c|object_ref_start|\u003e",
        "\u003c|object_ref_end|\u003e",
        "\u003c|box_start|\u003e",
        "\u003c|box_end|\u003e",
        "\u003c|quad_start|\u003e",
        "\u003c|quad_end|\u003e",
        "\u003c|vision_start|\u003e",
        "\u003c|vision_end|\u003e",
        "\u003c|vision_pad|\u003e",
        "\u003c|image_pad|\u003e",
        "\u003c|video_pad|\u003e",
        "\u003c|audio_start|\u003e",
        "\u003c|audio_end|\u003e",
    ];

    /// <summary>Removes thought blocks (including an unclosed tail), strips
    /// control-token text, and trims whitespace.</summary>
    public static string Clean(string raw)
    {
        string s = RemoveBlock(raw, ThinkOpen, ThinkClose);
        s = RemoveBlock(s, ChannelThoughtOpen, ChannelClose);

        foreach (string token in ControlTokens)
        {
            s = s.Replace(token, string.Empty, StringComparison.Ordinal);
        }

        return s.Trim();
    }

    private static string RemoveBlock(string text, string open, string close)
    {
        while (true)
        {
            int start = text.IndexOf(open, StringComparison.Ordinal);
            if (start < 0)
            {
                return text;
            }

            int end = text.IndexOf(close, start + open.Length, StringComparison.Ordinal);
            text = end < 0
                ? text[..start]
                : text[..start] + text[(end + close.Length)..];
        }
    }
}
