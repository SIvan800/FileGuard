namespace FileGuard.Simulator.Scenarios;

/// <summary>
/// A short ordinary working session, for checking that FileGuard stays quiet. It does what people and programs do all the time, with a
/// pause between the steps (a second by default), and what it does depends on the type of the file:
///  - text files are edited by adding a line;
///  - Word documents are edited, and saved the way Word saves: the whole .docx is written again, once directly and once through a temporary
///    file that is renamed over the original. Such a save changes every byte of a compressed file although the document only gained a sentence,
///    which is exactly what must not be mistaken for an encryption;
///  - PDFs and images are only renamed, without changing the suffix, because people do not edit them by hand;
///  - for all types a few files are renamed in this way (report-001.txt becomes report-001-final.txt).
/// --types limits the session to some types (for example only "office" for a test of document saves), and --files sets how many files of
/// each type are edited (3 by default).
/// </summary>
public sealed class LegitimateSessionScenario : ISimulationScenario
{
    private const int DefaultEdits = 3;
    private const int Renames = 3;

    public string Name => "legit-session";

    public string Description => "An ordinary working session: edits text, edits and saves Word documents the way Word does (the whole file is rewritten), and renames files without changing the suffix.";

    public bool IsLegitimate => true;

    public async Task RunAsync(SimulationContext context)
    {
        var files = context.Files;
        var types = context.Options.Types;
        var edits = context.Options.Files ?? DefaultEdits;
        var random = new Random(files.Seed + 2);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        IEnumerable<string> Fresh(TestFileType type) =>
            types.Includes(type) ? files.ListedPathsOf(type).Where(path => !used.Contains(path)).ToList() : [];

        foreach (var path in Fresh(TestFileType.Text).Take(edits))
        {
            used.Add(path);
            files.Overwrite(path, [.. files.ReadAll(path), .. System.Text.Encoding.ASCII.GetBytes("\n" + TestFileGenerator.SentenceFor(random))]);
            await context.PauseAsync(TimeSpan.FromSeconds(1));
        }

        // The document is saved in place.
        foreach (var path in Fresh(TestFileType.Office).Take(edits))
        {
            used.Add(path);
            files.Overwrite(path, DocxBuilder.AddParagraph(files.ReadAll(path), TestFileGenerator.SentenceFor(random)));
            await context.PauseAsync(TimeSpan.FromSeconds(1));
        }

        // The document is saved through a temporary file that replaces the original.
        foreach (var path in Fresh(TestFileType.Office).Take(edits))
        {
            used.Add(path);
            var temporary = path + ".tmp";
            files.Create(temporary, DocxBuilder.AddParagraph(files.ReadAll(path), TestFileGenerator.SentenceFor(random)), TestFileType.Office);
            files.Rename(temporary, path, replaceExisting: true);
            await context.PauseAsync(TimeSpan.FromSeconds(1));
        }

        // A few files of the types that people only rename, one type after the other, keep their suffix.
        var renameCandidates = new[] { TestFileType.Pdf, TestFileType.Image, TestFileType.Text, TestFileType.Office }
            .Select(type => Fresh(type).ToList())
            .ToList();

        var renamed = 0;
        for (var round = 0; renamed < Renames && renameCandidates.Any(list => round < list.Count); round++)
        {
            foreach (var list in renameCandidates.Where(list => round < list.Count))
            {
                if (renamed == Renames)
                {
                    break;
                }

                var path = list[round];
                var suffix = Path.GetExtension(path);
                files.Rename(path, path[..^suffix.Length] + "-final" + suffix);
                renamed++;
                await context.PauseAsync(TimeSpan.FromSeconds(1));
            }
        }
    }
}
