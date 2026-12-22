using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FileGuard.Simulator;

namespace FileGuard.IntegrationTests.Simulation;

/// <summary>
/// The structure of the files that the simulator builds by itself: Word documents, PDFs and JPEG images. These tests check what can be
/// checked without opening the files in a program: that the parts are there, that the offsets and lengths inside the files are right, that the
/// text can be read back, and that the same input always gives the same bytes. A program has still to open a sample of each: see the README
/// of the simulator. The JPEG encoder was also checked once by decoding its files with an independent decoder (Pillow).
/// </summary>
public class FileBuilderTests
{
    private static readonly string[] Paragraphs = ["First paragraph of the document.", "Second one, with <angle brackets> & an ampersand \"quoted\".", "Third."];

    private static IReadOnlyList<string> Lines(int count, int seed = 1) =>
        [.. Encoding.ASCII.GetString(SampleText.Make(new Random(seed), count * 150)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Take(count)];

    // ---- Word documents

    [Fact]
    public void ADocx_IsAZipWithTheThreeRequiredParts_AndEveryPartIsWellFormedXml()
    {
        var docx = DocxBuilder.Build(Paragraphs);

        using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
        Assert.Equal(["[Content_Types].xml", "_rels/.rels", "word/document.xml"], zip.Entries.Select(e => e.FullName));
        Assert.All(zip.Entries, entry =>
        {
            using var stream = entry.Open();
            Assert.NotNull(XDocument.Load(stream).Root);
        });
        Assert.Equal("PK", Encoding.ASCII.GetString(docx, 0, 2));
    }

    [Fact]
    public void TheParagraphs_CanBeReadBack_IncludingSpecialCharacters()
    {
        Assert.Equal(Paragraphs, DocxBuilder.ReadParagraphs(DocxBuilder.Build(Paragraphs)));
    }

    [Fact]
    public void TheContentTypesNameTheDocumentPart_AndTheRelationshipsPointToIt()
    {
        using var zip = new ZipArchive(new MemoryStream(DocxBuilder.Build(Paragraphs)), ZipArchiveMode.Read);

        string Read(string name)
        {
            using var reader = new StreamReader(zip.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }

        Assert.Contains("/word/document.xml", Read("[Content_Types].xml"));
        Assert.Contains("wordprocessingml.document.main+xml", Read("[Content_Types].xml"));
        Assert.Contains("Target=\"word/document.xml\"", Read("_rels/.rels"));
        Assert.Contains("officeDocument", Read("_rels/.rels"));
    }

    [Fact]
    public void AddingAParagraph_KeepsTheDocumentValid_AndWritesTheWholeFileAgain()
    {
        var before = DocxBuilder.Build(Lines(200));

        var after = DocxBuilder.AddParagraph(before, "One more sentence.");

        Assert.Equal([.. DocxBuilder.ReadParagraphs(before), "One more sentence."], DocxBuilder.ReadParagraphs(after));
        Assert.NotEqual(before, after);
        Assert.True(after.Length > before.Length);
    }

    [Fact]
    public void TheSameParagraphs_GiveTheSameBytes()
    {
        Assert.Equal(DocxBuilder.Build(Lines(100)), DocxBuilder.Build(Lines(100)));
        Assert.NotEqual(DocxBuilder.Build(Lines(100, seed: 1)), DocxBuilder.Build(Lines(100, seed: 2)));
    }

    // A fact about the file, not a requirement on FileGuard: a compressed document starts with a high entropy.
    [Fact]
    public void ADocxHasAHighEntropy_BecauseItIsCompressed()
    {
        Assert.True(SimulationSupport.Entropy(DocxBuilder.Build(Lines(300))) > 7.0);
    }

    // ---- PDFs

    private static string Text(byte[] pdf) => Encoding.Latin1.GetString(pdf);

    [Fact]
    public void APdf_HasTheHeaderAndTheEndMarker()
    {
        var pdf = PdfBuilder.Build(Lines(10));

        Assert.StartsWith("%PDF-1.4\n", Text(pdf));
        Assert.EndsWith("%%EOF\n", Text(pdf));
    }

    [Fact]
    public void EveryEntryOfTheCrossReferenceTable_PointsAtItsObject_AndStartxrefPointsAtTheTable()
    {
        var text = Text(PdfBuilder.Build(Lines(130)));

        var startxref = long.Parse(Regex.Match(text, @"startxref\n(\d+)\n%%EOF").Groups[1].Value);
        Assert.Equal("xref", text.Substring((int)startxref, 4));

        var header = Regex.Match(text[(int)startxref..], @"xref\n0 (\d+)\n");
        var count = int.Parse(header.Groups[1].Value);
        var table = text[((int)startxref + header.Length)..].Split('\n').Take(count).ToList();

        Assert.Equal("0000000000 65535 f ", table[0]);
        Assert.All(table.Skip(1).Select((entry, index) => (Entry: entry, Number: index + 1)), item =>
        {
            Assert.Equal(19, item.Entry.Length); // 20 bytes with the line end
            var offset = int.Parse(item.Entry[..10]);
            Assert.StartsWith($"{item.Number} 0 obj\n", text[offset..]);
        });
    }

    [Fact]
    public void ThePagesAreListed_AndEachContentStreamHasItsDeclaredLength_AndDecompressesToTheText()
    {
        var lines = Lines(130); // 58 lines per page, so three pages
        var text = Text(PdfBuilder.Build(lines));

        Assert.Contains("/Count 3", text);
        Assert.Equal(3, Regex.Matches(text, "/Type /Page /Parent").Count);

        var decompressed = new StringBuilder();
        foreach (Match stream in Regex.Matches(text, @"/Length (\d+) /Filter /FlateDecode >>\nstream\n"))
        {
            var length = int.Parse(stream.Groups[1].Value);
            var start = stream.Index + stream.Length;
            Assert.Equal("\nendstream", text.Substring(start + length, 10));

            using var zlib = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(text.Substring(start, length))), CompressionMode.Decompress);
            using var reader = new StreamReader(zlib, Encoding.Latin1);
            decompressed.Append(reader.ReadToEnd());
        }

        var shown = Regex.Matches(decompressed.ToString(), @"^\((.*)\) Tj T\*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value);
        Assert.Equal(lines, shown);
    }

    [Fact]
    public void ParenthesesAndBackslashesInTheText_AreEscaped()
    {
        var text = Text(PdfBuilder.Build(["a (b) c \\ d"]));

        using var zlib = new ZLibStream(new MemoryStream(Encoding.Latin1.GetBytes(StreamOf(text))), CompressionMode.Decompress);
        using var reader = new StreamReader(zlib, Encoding.Latin1);
        Assert.Contains(@"(a \(b\) c \\ d) Tj", reader.ReadToEnd());
    }

    private static string StreamOf(string pdf)
    {
        var match = Regex.Match(pdf, @"/Length (\d+) /Filter /FlateDecode >>\nstream\n");
        return pdf.Substring(match.Index + match.Length, int.Parse(match.Groups[1].Value));
    }

    [Fact]
    public void AnEmptyDocument_StillHasOnePage()
    {
        Assert.Contains("/Count 1", Text(PdfBuilder.Build([])));
    }

    [Fact]
    public void TheSameLines_GiveTheSameBytes()
    {
        Assert.Equal(PdfBuilder.Build(Lines(100)), PdfBuilder.Build(Lines(100)));
    }

    [Fact]
    public void APdfHasAHighEntropy_BecauseItsTextIsCompressed()
    {
        Assert.True(SimulationSupport.Entropy(PdfBuilder.Build(Lines(300))) > 7.0);
    }

    // ---- JPEG images

    private static List<(byte Marker, int Offset, int Length)> Segments(byte[] jpeg)
    {
        var result = new List<(byte, int, int)>();
        var position = 2; // after the start-of-image marker
        while (position < jpeg.Length)
        {
            Assert.Equal(0xFF, jpeg[position]);
            var marker = jpeg[position + 1];
            if (marker == 0xD9)
            {
                result.Add((marker, position, 0));
                break;
            }

            var length = (jpeg[position + 2] << 8) | jpeg[position + 3];
            result.Add((marker, position, length));
            position += 2 + length;

            if (marker == 0xDA)
            {
                // The compressed data runs up to the end-of-image marker; an FF inside it is always followed by a zero.
                var end = jpeg.Length - 2;
                for (var i = position; i < end; i++)
                {
                    if (jpeg[i] == 0xFF)
                    {
                        Assert.Equal(0x00, jpeg[i + 1]);
                        i++;
                    }
                }

                position = end;
            }
        }

        return result;
    }

    [Fact]
    public void AJpeg_HasTheMarkersInTheRightOrder_AndEndsWithTheEndOfImageMarker()
    {
        var jpeg = JpegBuilder.Build(new Random(1), 64, 40);

        Assert.Equal([0xFF, 0xD8, 0xFF, 0xE0], jpeg.Take(4));
        Assert.Equal([0xFF, 0xD9], jpeg.TakeLast(2));
        Assert.Equal([0xE0, 0xDB, 0xC0, 0xC4, 0xC4, 0xDA, 0xD9], Segments(jpeg).Select(s => s.Marker));
    }

    [Fact]
    public void TheFrameHeader_HasTheRequestedSize_AndEachHuffmanTableIsConsistent()
    {
        var jpeg = JpegBuilder.Build(new Random(1), 64, 40);
        var segments = Segments(jpeg);

        var frame = segments.Single(s => s.Marker == 0xC0).Offset;
        Assert.Equal(40, (jpeg[frame + 5] << 8) | jpeg[frame + 6]); // height
        Assert.Equal(64, (jpeg[frame + 7] << 8) | jpeg[frame + 8]); // width

        Assert.All(segments.Where(s => s.Marker == 0xC4), table =>
        {
            var counts = jpeg.Skip(table.Offset + 5).Take(16).Sum(b => b); // how many codes of each length
            Assert.Equal(table.Length - 2 - 1 - 16, counts); // the values that follow
        });

        var quantization = segments.Single(s => s.Marker == 0xDB);
        Assert.Equal(2 + 65, quantization.Length);
    }

    [Fact]
    public void TheSameGenerator_GivesTheSameImage_AndADifferentOneGivesAnotherImage()
    {
        Assert.Equal(JpegBuilder.Build(new Random(5), 64, 64), JpegBuilder.Build(new Random(5), 64, 64));
        Assert.NotEqual(JpegBuilder.Build(new Random(5), 64, 64), JpegBuilder.Build(new Random(6), 64, 64));
    }

    [Theory]
    [InlineData(0, 8)]
    [InlineData(63, 64)]
    [InlineData(64, 12)]
    public void TheSizeOfAnImage_MustBeAMultipleOfEight(int width, int height)
    {
        Assert.Throws<ArgumentException>(() => JpegBuilder.Build(new Random(1), width, height));
    }

    [Fact]
    public void AJpegHasAHighEntropy_BecauseItIsCompressedNoise()
    {
        Assert.True(SimulationSupport.Entropy(JpegBuilder.Build(new Random(1), 200, 200)) > 7.0);
    }

    // ---- the selection of types

    [Theory]
    [InlineData("text", TestFileType.Text)]
    [InlineData("OFFICE", TestFileType.Office)]
    [InlineData("pdf,image", TestFileType.Pdf | TestFileType.Image)]
    [InlineData(" text , pdf ", TestFileType.Text | TestFileType.Pdf)]
    [InlineData("all", TestFileType.All)]
    [InlineData("text,all", TestFileType.All)]
    public void TheTypesList_IsRead(string text, TestFileType expected)
    {
        Assert.Equal(expected, TestFileTypes.Parse(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",")]
    [InlineData("docx")]
    [InlineData("text,jpg")]
    public void AnUnknownOrEmptyTypesList_IsRefused(string text)
    {
        Assert.Throws<FormatException>(() => TestFileTypes.Parse(text));
    }

    [Fact]
    public void TheTypesAreWrittenAsTheyAreRead()
    {
        Assert.Equal("text,pdf", TestFileTypes.Format(TestFileType.Text | TestFileType.Pdf));
        Assert.Equal("all", TestFileTypes.Format(TestFileType.All));
        Assert.Equal(TestFileType.Image | TestFileType.Office, TestFileTypes.Parse(TestFileTypes.Format(TestFileType.Image | TestFileType.Office)));
    }
}
