using System.IO.Compression;
using System.Text;

namespace FileGuard.Simulator;

/// <summary>
/// Builds real PDF documents without any library. The file has the parts a PDF reader expects: the header, a catalog, a list of pages,
/// a font, and for each page a content stream holding its lines of text, compressed with Flate as most PDFs are, then the cross-reference
/// table (the list of where each object starts, in bytes), the trailer and the end marker. The offsets in the table are measured while
/// writing, so a reader can open the file.
/// Because the text is compressed, a PDF has a high entropy before anything is done to it, like a .docx.
/// The same lines always give the same bytes.
/// </summary>
public static class PdfBuilder
{
    private const int LinesPerPage = 58;

    public static byte[] Build(IReadOnlyList<string> lines)
    {
        var pages = Math.Max(1, (lines.Count + LinesPerPage - 1) / LinesPerPage);

        // Object numbers: 1 catalog, 2 page list, 3 font, then a page and its content stream for each page.
        var offsets = new List<long>();
        using var output = new MemoryStream();

        void Write(string text) => output.Write(Encoding.Latin1.GetBytes(text));
        void StartObject(int number)
        {
            offsets.Add(output.Position);
            Write($"{number} 0 obj\n");
        }

        Write("%PDF-1.4\n");
        output.Write([0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A]); // a comment of high bytes, which tells programs that the file is binary

        StartObject(1);
        Write("<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        StartObject(2);
        Write($"<< /Type /Pages /Count {pages} /Kids [{string.Join(' ', Enumerable.Range(0, pages).Select(page => $"{4 + (2 * page)} 0 R"))}] >>\nendobj\n");

        StartObject(3);
        Write("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");

        for (var page = 0; page < pages; page++)
        {
            var pageNumber = 4 + (2 * page);
            var contentNumber = pageNumber + 1;

            StartObject(pageNumber);
            Write($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents {contentNumber} 0 R >>\nendobj\n");

            var compressed = Compress(PageText(lines.Skip(page * LinesPerPage).Take(LinesPerPage)));
            StartObject(contentNumber);
            Write($"<< /Length {compressed.Length} /Filter /FlateDecode >>\nstream\n");
            output.Write(compressed);
            Write("\nendstream\nendobj\n");
        }

        var crossReference = output.Position;
        Write($"xref\n0 {offsets.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            Write($"{offset:0000000000} 00000 n \n"); // every entry is exactly 20 bytes long
        }

        Write($"trailer\n<< /Size {offsets.Count + 1} /Root 1 0 R >>\nstartxref\n{crossReference}\n%%EOF\n");
        return output.ToArray();
    }

    private static string PageText(IEnumerable<string> lines)
    {
        var text = new StringBuilder("BT\n/F1 9 Tf\n12 TL\n50 792 Td\n");
        foreach (var line in lines)
        {
            text.Append('(').Append(line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")).Append(") Tj T*\n");
        }

        return text.Append("ET\n").ToString();
    }

    private static byte[] Compress(string text)
    {
        using var stream = new MemoryStream();
        using (var zlib = new ZLibStream(stream, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(Encoding.Latin1.GetBytes(text));
        }

        return stream.ToArray();
    }
}
