using System.Text;

namespace FileGuard.Simulator;

/// <summary>
/// Makes ordinary-looking English text of a given size from a small word list, using the random generator it is given, so the same
/// generator state always gives the same text. Such text has a low entropy (about 4 bits per byte), like a real document, which is what
/// makes the jump to about 8 bits after "encryption" visible.
/// </summary>
public static class SampleText
{
    private static readonly string[] Words =
    [
        "the", "report", "budget", "meeting", "project", "customer", "invoice", "schedule", "review", "quarter", "market", "team",
        "plan", "design", "update", "release", "contract", "payment", "office", "travel", "summary", "agenda", "request", "approval",
        "service", "support", "account", "balance", "forecast", "supplier", "delivery", "order", "policy", "training", "document",
        "draft", "final", "version", "notes", "action", "owner", "deadline", "status", "risk", "issue", "resolved", "pending",
        "weekly", "monthly", "annual", "result", "goal", "target", "growth", "cost", "income", "profit", "client", "product",
    ];

    /// <summary>
    /// Text of exactly <paramref name="length"/> bytes (the text is plain ASCII).
    /// </summary>
    public static byte[] Make(Random random, int length)
    {
        var text = new StringBuilder(length + 16);

        while (text.Length < length)
        {
            var wordsInLine = random.Next(8, 15);
            for (var i = 0; i < wordsInLine; i++)
            {
                text.Append(Words[random.Next(Words.Length)]).Append(i == wordsInLine - 1 ? '\n' : ' ');
            }
        }

        text.Length = length;
        return Encoding.ASCII.GetBytes(text.ToString());
    }
}
