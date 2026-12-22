namespace FileGuard.Simulator;

/// <summary>
/// Reads and writes a selection of test file types as text, as used by the --types option: "text", "office", "pdf", "image" or "all",
/// separated by commas.
/// </summary>
public static class TestFileTypes
{
    private static readonly (string Name, TestFileType Type)[] Names =
    [
        ("text", TestFileType.Text),
        ("office", TestFileType.Office),
        ("pdf", TestFileType.Pdf),
        ("image", TestFileType.Image),
    ];

    /// <summary>
    /// Reads a comma-separated list such as "text,pdf". Throws a <see cref="FormatException"/> that names the unknown type.
    /// </summary>
    public static TestFileType Parse(string text)
    {
        var selection = TestFileType.None;

        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (string.Equals(part, "all", StringComparison.OrdinalIgnoreCase))
            {
                selection |= TestFileType.All;
                continue;
            }

            var match = Names.FirstOrDefault(n => string.Equals(n.Name, part, StringComparison.OrdinalIgnoreCase));
            if (match.Name is null)
            {
                throw new FormatException($"Unknown file type '{part}'. The types are text, office, pdf, image and all.");
            }

            selection |= match.Type;
        }

        return selection == TestFileType.None
            ? throw new FormatException("At least one file type is needed: text, office, pdf, image or all.")
            : selection;
    }

    /// <summary>
    /// The lower-case names of the types in a selection, for example "text,pdf"; "all" when all four are selected.
    /// </summary>
    public static string Format(TestFileType selection) =>
        selection == TestFileType.All
            ? "all"
            : string.Join(',', Names.Where(n => selection.HasFlag(n.Type)).Select(n => n.Name));

    public static bool Includes(this TestFileType selection, TestFileType type) => (selection & type) != 0;
}
