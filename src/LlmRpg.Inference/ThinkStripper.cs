using System.Runtime.CompilerServices;

namespace LlmRpg.Inference;

/// <summary>
/// Stream wrapper for the in-process backend (which runs with
/// <c>DecodeSpecialTokens = true</c> so control tokens are visible as text):
/// strips Raon-1 nano's thinking block and control-token text so callers only
/// see the NPC's spoken answer.
/// </summary>
/// <remarks>
/// The generation prompt ends with <c>&lt;think&gt;\n</c>, so generation
/// starts inside the thinking block; the model closes it with
/// <c>&lt;/think&gt;</c> (token 259214) before the answer, and ends the turn
/// with <c>&lt;|im_end|&gt;</c> (token 259202, also the EOS token). Thinking
/// must never reach the player or the stored history.
/// The sidecar backend does not need this: llama-server already splits
/// reasoning_content from content.
/// </remarks>
internal sealed class ThinkStripper
{
    /// <summary>
    /// Control-token texts as decoded with <c>DecodeSpecialTokens = true</c>
    /// (raon-1-nano GGUF vocab ids 259200–259215).
    /// </summary>
    private static readonly string[] ControlTokens =
    [
        "<|endoftext|>", "<|im_start|>", "<|im_end|>",
        "<tool_call>", "</tool_call>", "<tool_response>", "</tool_response>",
        "<|fim_prefix|>", "<|fim_middle|>", "<|fim_suffix|>", "<|fim_pad|>",
        "<|repo_name|>", "<|file_sep|>",
        "<think>", "</think>", "<|reserved_0|>",
    ];

    private const string ThinkClose = "</think>";

    private string _buffer = "";
    private bool _closedThinking;

    /// <summary>Feed a raw stream chunk; returns the answer text safe to emit.</summary>
    public IEnumerable<string> Feed(string chunk)
    {
        _buffer += chunk;

        if (!_closedThinking)
        {
            var idx = _buffer.IndexOf(ThinkClose, StringComparison.Ordinal);
            if (idx < 0)
            {
                // Still thinking — hold everything; thinking must not leak.
                return [];
            }
            _buffer = _buffer[(idx + ThinkClose.Length)..];
            _closedThinking = true;
        }

        // Answer mode: emit, but hold back a trailing fragment that could be
        // the start of a control token split across chunk boundaries, and
        // strip complete control tokens from the emitted portion (the EOS
        // token <|im_end|> arrives intact as the final chunk — it must not
        // reach the player; holding back only incomplete prefixes would let
        // it through).
        var safe = SafeEmitLength(_buffer);
        if (safe <= 0)
        {
            return [];
        }
        var emitPortion = _buffer[..safe];
        _buffer = _buffer[safe..];
        var emit = StripControlTokens(emitPortion);
        return string.IsNullOrEmpty(emit) ? [] : [emit];
    }

    /// <summary>End of stream: flush the held-back tail (control text stripped).
    /// If thinking never closed, the model produced no answer — emit nothing
    /// (the engine falls back to canned lines).</summary>
    public IEnumerable<string> Flush()
    {
        if (!_closedThinking)
        {
            _buffer = "";
            return [];
        }
        var rest = StripControlTokens(_buffer);
        _buffer = "";
        return string.IsNullOrEmpty(rest) ? [] : [rest];
    }

    /// <summary>
    /// Cleans a raw assistant stream capture (as stored by ChatSession's
    /// history) down to the spoken answer: drops the thinking region and all
    /// control-token text. Returns "" when thinking never closed.
    /// </summary>
    public static string CleanHistoryText(string raw)
    {
        var close = raw.IndexOf(ThinkClose, StringComparison.Ordinal);
        if (close < 0)
        {
            return "";
        }
        return StripControlTokens(raw[(close + ThinkClose.Length)..]).Trim();
    }

    /// <summary>Wraps a raw token stream, yielding only the answer.</summary>
    public static async IAsyncEnumerable<string> StripAsync(
        IAsyncEnumerable<string> source,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var stripper = new ThinkStripper();
        await foreach (var chunk in source)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var emit in stripper.Feed(chunk))
            {
                yield return emit;
            }
        }
        foreach (var emit in stripper.Flush())
        {
            yield return emit;
        }
    }

    /// <summary>Longest suffix of <paramref name="s"/> that is a proper prefix
    /// of any control token (hold-back so markers split across chunks are not
    /// partially emitted).</summary>
    private static int SafeEmitLength(string s)
    {
        var hold = 0;
        foreach (var token in ControlTokens)
        {
            var max = Math.Min(token.Length - 1, s.Length);
            for (var len = max; len > hold; len--)
            {
                if (s.EndsWith(token.AsSpan(0, len), StringComparison.Ordinal))
                {
                    hold = len;
                    break;
                }
            }
        }
        return s.Length - hold;
    }

    private static string StripControlTokens(string s)
    {
        foreach (var token in ControlTokens)
        {
            s = s.Replace(token, "", StringComparison.Ordinal);
        }
        return s;
    }
}