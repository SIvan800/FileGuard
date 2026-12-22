using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace FileGuard.Simulator;

/// <summary>
/// Builds real Word documents (.docx) without any library. A .docx is a zip file of XML parts; the smallest set that Word accepts is
/// the content types list, the package relationships and the document itself, and that is what is written here, with the text as paragraphs.
/// Because the content is compressed, a .docx has a high entropy (about 7.5 to 8 bits per byte) before anything is done to it, which is the
/// point of using it: the entropy indicator has little room to see an encryption of such a file.
/// The same paragraphs always give the same bytes (the zip entries carry a fixed time), so a reset can restore a file exactly.
/// <see cref="AddParagraph"/> imitates what a save from Word does: the whole zip is written again, so the file changes completely
/// although the document only gained a sentence.
/// </summary>
public static class DocxBuilder
{
    private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly DateTimeOffset EntryTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private const string ContentTypes =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
        "</Types>";

    private const string PackageRelationships =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
        "</Relationships>";

    public static byte[] Build(IReadOnlyList<string> paragraphs)
    {
        var document = new StringBuilder();
        document.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        document.Append($"<w:document xmlns:w=\"{WordNamespace}\"><w:body>");

        foreach (var paragraph in paragraphs)
        {
            document.Append("<w:p><w:r><w:t xml:space=\"preserve\">").Append(SecurityElement.Escape(paragraph)).Append("</w:t></w:r></w:p>");
        }

        document.Append("<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr>");
        document.Append("</w:body></w:document>");

        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            AddEntry(zip, "[Content_Types].xml", ContentTypes);
            AddEntry(zip, "_rels/.rels", PackageRelationships);
            AddEntry(zip, "word/document.xml", document.ToString());
        }

        return stream.ToArray();
    }

    /// <summary>
    /// The text of each paragraph of a document made by <see cref="Build"/>.
    /// </summary>
    public static IReadOnlyList<string> ReadParagraphs(byte[] docx)
    {
        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        using var part = zip.GetEntry("word/document.xml")!.Open();
        XNamespace w = WordNamespace;

        return [.. XDocument.Load(part).Descendants(w + "p").Select(paragraph => string.Concat(paragraph.Descendants(w + "t").Select(t => t.Value)))];
    }

    /// <summary>
    /// Returns the document with one more paragraph at the end. The whole file is built again, as a program that saves a document does.
    /// </summary>
    public static byte[] AddParagraph(byte[] docx, string paragraph) =>
        Build([.. ReadParagraphs(docx), paragraph]);

    private static void AddEntry(ZipArchive zip, string name, string text)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = EntryTime;

        using var stream = entry.Open();
        var bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes);
    }
}
