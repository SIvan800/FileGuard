using System.Text;

namespace FileGuard.Simulator;

/// <summary>
/// Creates the files of the experiment inside the sandbox, and makes new content of each type. The same seed and number always give the
/// same names, sizes and content, so an experiment can be repeated and a reset restores exactly what was there.
/// The files are a TEST COVERAGE MIX: every type is present in a useful number so that each can be attacked and measured on its own.
/// It is NOT meant to represent the files of an average computer, and no result should be read as if it did. In every 20 files there are
/// 8 text files, 5 Word documents, 4 PDFs and 3 images.
/// </summary>
public static class TestFileGenerator
{
    private static readonly string[] TextNames = ["report", "notes", "data"];
    private static readonly string[] TextSuffixes = [".txt", ".md", ".csv"];

    // The order of the types in each group of 20 files, mixed so that no type comes in a long run.
    private static readonly TestFileType[] Pattern =
    [
        TestFileType.Text, TestFileType.Office, TestFileType.Text, TestFileType.Pdf, TestFileType.Text,
        TestFileType.Image, TestFileType.Text, TestFileType.Office, TestFileType.Text, TestFileType.Pdf,
        TestFileType.Text, TestFileType.Office, TestFileType.Image, TestFileType.Text, TestFileType.Pdf,
        TestFileType.Office, TestFileType.Text, TestFileType.Image, TestFileType.Office, TestFileType.Pdf,
    ];

    public static void Generate(SandboxFiles files, int count, int seed)
    {
        var random = new Random(seed);

        for (var number = 1; number <= count; number++)
        {
            var type = Pattern[(number - 1) % Pattern.Length];
            files.Create(PathOf(type, number), MakeContent(type, random), type);
        }

        files.Seed = seed;
        files.FileCount = count;
    }

    /// <summary>
    /// New ordinary content of the given type, valid for the type, with a size that varies from file to file (a text of 4 to 40 KB,
    /// or the document or image that holds such a text or a picture of a similar size).
    /// </summary>
    public static byte[] MakeContent(TestFileType type, Random random)
    {
        switch (type)
        {
            case TestFileType.Office:
                return DocxBuilder.Build(Lines(random));

            case TestFileType.Pdf:
                return PdfBuilder.Build(Lines(random));

            case TestFileType.Image:
                return JpegBuilder.Build(random, 8 * random.Next(20, 41), 8 * random.Next(20, 41));

            default:
                return SampleText.Make(random, random.Next(4_000, 40_000));
        }
    }

    /// <summary>
    /// The sentence that a legitimate edit adds to a document.
    /// </summary>
    public static string SentenceFor(Random random) =>
        Encoding.ASCII.GetString(SampleText.Make(random, 80)).Replace('\n', ' ').Trim();

    private static string[] Lines(Random random) =>
        Encoding.ASCII.GetString(SampleText.Make(random, random.Next(4_000, 40_000)))
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static string PathOf(TestFileType type, int number) => type switch
    {
        TestFileType.Office => Path.Combine("documents", $"proposal-{number:000}.docx"),
        TestFileType.Pdf => Path.Combine("documents", $"invoice-{number:000}.pdf"),
        TestFileType.Image => Path.Combine("pictures", $"picture-{number:000}.jpg"),
        _ => Path.Combine("documents", $"{TextNames[number % TextNames.Length]}-{number:000}{TextSuffixes[number % TextSuffixes.Length]}"),
    };
}
