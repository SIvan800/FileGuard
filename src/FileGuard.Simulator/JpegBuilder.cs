namespace FileGuard.Simulator;

/// <summary>
/// Builds real JPEG files without any library: a small baseline encoder for a grey image, using the standard tables of the JPEG specification
/// (Annex K). The picture is synthetic (a smooth pattern with noise, from the random generator it is given), so it is a valid image that any
/// viewer opens, but it is not a photograph. The noise is what gives the compressed data the high entropy (about 7.5 to 8 bits per byte)
/// of a real photo, which is the point of using it: the entropy indicator has little room to see an encryption of such a file.
/// The steps are the usual ones: the picture is cut into blocks of 8 by 8 pixels, each block is transformed (DCT), divided by the quantization
/// table, and the resulting numbers are written with the standard Huffman codes. The same generator state always gives the same bytes.
/// </summary>
public static class JpegBuilder
{
    // The luminance quantization table of the specification (K.1), at about quality 75, in the zigzag order used by the file.
    private static readonly int[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];

    private static readonly int[] BaseQuantization =
    [
        16, 11, 10, 16, 24, 40, 51, 61,
        12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56,
        14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77,
        24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101,
        72, 92, 95, 98, 112, 100, 103, 99,
    ];

    // The standard Huffman tables for luminance (K.3 and K.5): how many codes there are of each length 1 to 16, and the values in code order.
    private static readonly byte[] DcBits = [0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0];
    private static readonly byte[] DcValues = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11];

    private static readonly byte[] AcBits = [0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7D];

    private static readonly byte[] AcValues =
    [
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
        0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xA1, 0x08, 0x23, 0x42, 0xB1, 0xC1, 0x15, 0x52, 0xD1, 0xF0,
        0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0A, 0x16, 0x17, 0x18, 0x19, 0x1A, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2A, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3A, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
        0x4A, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5A, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
        0x6A, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7A, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8A, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9A, 0xA2, 0xA3, 0xA4, 0xA5, 0xA6, 0xA7,
        0xA8, 0xA9, 0xAA, 0xB2, 0xB3, 0xB4, 0xB5, 0xB6, 0xB7, 0xB8, 0xB9, 0xBA, 0xC2, 0xC3, 0xC4, 0xC5,
        0xC6, 0xC7, 0xC8, 0xC9, 0xCA, 0xD2, 0xD3, 0xD4, 0xD5, 0xD6, 0xD7, 0xD8, 0xD9, 0xDA, 0xE1, 0xE2,
        0xE3, 0xE4, 0xE5, 0xE6, 0xE7, 0xE8, 0xE9, 0xEA, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF8,
        0xF9, 0xFA,
    ];

    // cos(((2 * x) + 1) * u * pi / 16), for the position x in a block and the frequency u, calculated once.
    private static readonly double[] Cosines = [.. Enumerable.Range(0, 64).Select(i => Math.Cos(((2 * (i / 8)) + 1) * (i % 8) * Math.PI / 16))];

    private static readonly Dictionary<byte, (int Code, int Length)> DcCodes = CodesOf(DcBits, DcValues);
    private static readonly Dictionary<byte, (int Code, int Length)> AcCodes = CodesOf(AcBits, AcValues);
    private static readonly int[] Quantization = [.. BaseQuantization.Select(value => Math.Clamp(((value * 50) + 50) / 100, 1, 255))];

    /// <summary>
    /// A JPEG file of <paramref name="width"/> by <paramref name="height"/> pixels; both must be multiples of 8 (so that blocks fit exactly).
    /// </summary>
    public static byte[] Build(Random random, int width, int height)
    {
        if (width % 8 != 0 || height % 8 != 0 || width < 8 || height < 8)
        {
            throw new ArgumentException("The width and the height must be multiples of 8.");
        }

        var pixels = MakePicture(random, width, height);
        using var file = new MemoryStream();

        Marker(file, 0xD8); // start of image

        Segment(file, 0xE0, [0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00]); // JFIF header

        var quantizationTable = new byte[65]; // precision and number 0, then the 64 values in zigzag order
        for (var i = 0; i < 64; i++)
        {
            quantizationTable[i + 1] = (byte)Quantization[ZigZag[i]];
        }

        Segment(file, 0xDB, quantizationTable);

        Segment(file, 0xC0, [8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 1, 1, 0x11, 0]); // baseline, one grey component

        Segment(file, 0xC4, [0x00, .. DcBits, .. DcValues]); // DC table 0
        Segment(file, 0xC4, [0x10, .. AcBits, .. AcValues]); // AC table 0

        Segment(file, 0xDA, [1, 1, 0x00, 0, 63, 0]); // start of scan

        var writer = new BitWriter(file);
        var previousDc = 0;
        var block = new double[64];
        var quantized = new int[64];

        for (var blockY = 0; blockY < height; blockY += 8)
        {
            for (var blockX = 0; blockX < width; blockX += 8)
            {
                for (var y = 0; y < 8; y++)
                {
                    for (var x = 0; x < 8; x++)
                    {
                        block[(y * 8) + x] = pixels[(((blockY + y) * width) + blockX) + x] - 128;
                    }
                }

                ForwardTransform(block, quantized);
                previousDc = WriteBlock(writer, quantized, previousDc);
            }
        }

        writer.Finish();
        Marker(file, 0xD9); // end of image
        return file.ToArray();
    }

    // A smooth pattern with noise. The noise is what makes the compressed data look like a photograph's, with a high entropy.
    private static byte[] MakePicture(Random random, int width, int height)
    {
        var pixels = new byte[width * height];
        var phaseX = random.NextDouble() * Math.PI;
        var phaseY = random.NextDouble() * Math.PI;

        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var value = 128 + (55 * Math.Sin((x / 19.0) + phaseX)) + (40 * Math.Cos((y / 23.0) + phaseY)) + random.Next(-45, 46);
                pixels[(y * width) + x] = (byte)Math.Clamp((int)value, 0, 255);
            }
        }

        return pixels;
    }

    // The two-dimensional discrete cosine transform of a block of 8 by 8 values, divided by the quantization table and rounded.
    private static void ForwardTransform(double[] block, int[] quantized)
    {
        for (var v = 0; v < 8; v++)
        {
            for (var u = 0; u < 8; u++)
            {
                double sum = 0;
                for (var y = 0; y < 8; y++)
                {
                    for (var x = 0; x < 8; x++)
                    {
                        sum += block[(y * 8) + x] * Cosines[(x * 8) + u] * Cosines[(y * 8) + v];
                    }
                }

                var scale = (u == 0 ? 1 / Math.Sqrt(2) : 1) * (v == 0 ? 1 / Math.Sqrt(2) : 1) / 4;
                quantized[(v * 8) + u] = (int)Math.Round(sum * scale / Quantization[(v * 8) + u], MidpointRounding.AwayFromZero);
            }
        }
    }

    // Writes one block: the difference of its DC value from the previous block's, then the AC values in zigzag order as pairs of
    // (zeros before, size) with the number itself, ending with the end-of-block code. Returns the DC value for the next block.
    private static int WriteBlock(BitWriter writer, int[] quantized, int previousDc)
    {
        var difference = quantized[0] - previousDc;
        var size = SizeOf(difference);
        writer.Write(DcCodes[(byte)size]);
        writer.WriteNumber(difference, size);

        var zeros = 0;
        for (var i = 1; i < 64; i++)
        {
            var value = quantized[ZigZag[i]];

            if (value == 0)
            {
                zeros++;
                continue;
            }

            while (zeros > 15)
            {
                writer.Write(AcCodes[0xF0]); // sixteen zeros in a row
                zeros -= 16;
            }

            size = SizeOf(value);
            writer.Write(AcCodes[(byte)((zeros << 4) | size)]);
            writer.WriteNumber(value, size);
            zeros = 0;
        }

        if (zeros > 0)
        {
            writer.Write(AcCodes[0x00]); // end of block
        }

        return quantized[0];
    }

    private static int SizeOf(int value) => value == 0 ? 0 : 32 - int.LeadingZeroCount(Math.Abs(value));

    // The Huffman codes of a table, assigned as the specification says: by length, and in value order within a length.
    private static Dictionary<byte, (int Code, int Length)> CodesOf(byte[] bits, byte[] values)
    {
        var codes = new Dictionary<byte, (int, int)>();
        var code = 0;
        var index = 0;

        for (var length = 1; length <= 16; length++)
        {
            for (var i = 0; i < bits[length - 1]; i++)
            {
                codes[values[index++]] = (code++, length);
            }

            code <<= 1;
        }

        return codes;
    }

    private static void Marker(Stream stream, byte marker) => stream.Write([0xFF, marker]);

    private static void Segment(Stream stream, byte marker, byte[] content)
    {
        var length = content.Length + 2;
        stream.Write([0xFF, marker, (byte)(length >> 8), (byte)length]);
        stream.Write(content);
    }

    // Collects bits, writes whole bytes, and puts a zero byte after every 0xFF byte of the data so that it is not taken for a marker.
    private sealed class BitWriter(Stream stream)
    {
        private int _buffer;
        private int _count;

        public void Write((int Code, int Length) code) => Write(code.Code, code.Length);

        // A number as the specification writes it: the bits of the value, or of the value minus one when it is negative.
        public void WriteNumber(int value, int size)
        {
            if (size > 0)
            {
                Write(value < 0 ? (value - 1) & ((1 << size) - 1) : value, size);
            }
        }

        public void Write(int bits, int length)
        {
            for (var i = length - 1; i >= 0; i--)
            {
                _buffer = (_buffer << 1) | ((bits >> i) & 1);

                if (++_count == 8)
                {
                    Flush();
                }
            }
        }

        // The last byte is filled up with 1 bits.
        public void Finish()
        {
            while (_count != 0)
            {
                Write(1, 1);
            }
        }

        private void Flush()
        {
            stream.WriteByte((byte)_buffer);
            if (_buffer == 0xFF)
            {
                stream.WriteByte(0);
            }

            _buffer = 0;
            _count = 0;
        }
    }
}
