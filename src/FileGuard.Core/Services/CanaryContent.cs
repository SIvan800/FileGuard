using System.Security.Cryptography;
using System.Text;

namespace FileGuard.Core.Services;

/// <summary>
/// The text that every canary file contains. It is the same in every monitored directory and for every canary, which is what makes
/// the canary system simple: a file is "FileGuard's own canary" exactly when its hash equals the hash of this text, and restoring a canary
/// means writing this text again, so the restored file is identical to the one recorded in the baseline.
/// The text explains to a person who opens the file what it is and that it must be left alone. It is readable English (low entropy, like a
/// document) and about 2 KB long, which is above the minimum size of the entropy detector, so a canary that is encrypted also raises an
/// entropy signal. The lines are joined with "\n" in code, and not written as one literal, so the bytes do not depend on how the source
/// file's line endings are stored. Changing this text changes the hash of every canary, so baselines created earlier would no longer
/// match what a restore writes; --rebaseline fixes that.
/// </summary>
public static class CanaryContent
{
    private static readonly string[] Lines =
    [
        "This is a FileGuard canary file.",
        "",
        "FileGuard placed this file here on purpose. It is a decoy: nothing else uses it, and no program or person has any reason to open,",
        "change, rename or delete it. If this file changes or disappears, FileGuard treats that as a sign that something is modifying the",
        "files in this directory without your knowledge, for example ransomware, and it raises a warning.",
        "",
        "Please do not edit, move, rename or delete this file. Leave it exactly as it is. You do not need to read the rest of it.",
        "",
        "If you changed or deleted it by accident, nothing is broken. Start FileGuard with the option --restore-canaries and it will write",
        "this file again, with exactly this text.",
        "",
        "The remaining lines are only filler, so that the file has a realistic size and its content looks like an ordinary document.",
        "",
        "Meeting notes. The team agreed to review the schedule on Monday and to collect the open questions before then. Each person will",
        "send a short summary of their work to the group by the end of the week, and the summaries will be combined into one document.",
        "The budget for the next quarter was discussed briefly. Nothing was decided, and the topic will return at the next meeting, when",
        "the final numbers are available. Someone should check that the room is booked for that day, and that the projector works.",
        "",
        "Reminders. Send the signed forms back before the deadline. Update the contact list with the new phone numbers. Back up the",
        "photographs from the trip. Ask about the delivery that was promised last week. Renew the subscription before it expires, and",
        "keep the receipt together with the other papers for this year.",
        "",
        "Ideas to look at later. A simpler way to organise the shared folders. A short guide for new members of the group. A list of",
        "the tools that everyone uses, with a note about who knows each of them best. A regular time each month to tidy old files.",
        "",
        "End of the file.",
    ];

    /// <summary>
    /// The canary text.
    /// </summary>
    public static string Text { get; } = string.Join("\n", Lines) + "\n";

    /// <summary>
    /// The canary text as it is written to disk: UTF-8 without a byte order mark.
    /// </summary>
    public static ReadOnlyMemory<byte> Bytes { get; } = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(Text);

    /// <summary>
    /// The SHA-256 of the canary text, as lowercase hex, in the same form that FileContentReader produces.
    /// </summary>
    public static string Sha256 { get; } = Convert.ToHexStringLower(SHA256.HashData(Bytes.Span));
}
