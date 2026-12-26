namespace GufoManager.Core.Util;

/// <summary>
/// Ideas: a QR code for an address, so a phone can scan it instead of typing it. Byte mode, error correction level M,
/// versions 1 to 10 (up to 213 bytes, far more than an address needs). Follows ISO/IEC 18004; nothing is sent anywhere.
/// </summary>
public sealed class QrCode
{
    /// <summary>Modules per side (21 for version 1, 4 more per version).</summary>
    public int Size { get; }
    public int Version { get; }
    /// <summary>The mask the penalty rules picked (0 to 7).</summary>
    public int Mask { get; private set; }
    private readonly bool[,] _dark;      // [y, x]
    private readonly bool[,] _function;  // [y, x]

    public bool this[int x, int y] => _dark[y, x];

    // Level M, by version (index 0 unused)
    private static readonly int[] EccPerBlock = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 };
    private static readonly int[] Blocks = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
    public const int MaxVersion = 10;

    private QrCode(int version)
    {
        Version = version;
        Size = version * 4 + 17;
        _dark = new bool[Size, Size];
        _function = new bool[Size, Size];
    }

    /// <summary>The smallest code that holds the text (UTF-8). Throws when it's longer than version 10 holds.</summary>
    public static QrCode Encode(string text)
    {
        var data = System.Text.Encoding.UTF8.GetBytes(text);
        int version = 1;
        while (version <= MaxVersion && 4 + (version < 10 ? 8 : 16) + data.Length * 8 > DataCodewords(version) * 8) version++;
        if (version > MaxVersion) throw new ArgumentException("Too long for a QR code here.", nameof(text));

        // Mode, count, bytes, terminator, padding
        var bits = new List<bool>();
        void Put(int value, int count) { for (int i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0); }
        Put(0b0100, 4);
        Put(data.Length, version < 10 ? 8 : 16);
        foreach (var b in data) Put(b, 8);
        int capacity = DataCodewords(version) * 8;
        Put(0, Math.Min(4, capacity - bits.Count));
        Put(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var codewords = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) codewords[i >> 3] |= (byte)(0x80 >> (i & 7));

        var qr = new QrCode(version);
        qr.DrawFunctionPatterns();
        qr.DrawCodewords(AddEccAndInterleave(codewords, version));
        // The mask with the lowest penalty
        int best = 0, bestPenalty = int.MaxValue;
        for (int m = 0; m < 8; m++)
        {
            qr.ApplyMask(m);
            qr.DrawFormatBits(m);
            int p = qr.Penalty();
            if (p < bestPenalty) { best = m; bestPenalty = p; }
            qr.ApplyMask(m);   // XOR again undoes it
        }
        qr.Mask = best;
        qr.ApplyMask(best);
        qr.DrawFormatBits(best);
        return qr;
    }

    /// <summary>Raw data modules of a version, less the function patterns (in bits).</summary>
    private static int RawDataModules(int ver)
    {
        int result = (16 * ver + 128) * ver + 64;
        if (ver >= 2)
        {
            int align = ver / 7 + 2;
            result -= (25 * align - 10) * align - 55;
            if (ver >= 7) result -= 36;
        }
        return result;
    }

    public static int DataCodewords(int ver) => RawDataModules(ver) / 8 - EccPerBlock[ver] * Blocks[ver];

    public static byte[] AddEccAndInterleave(byte[] data, int ver)
    {
        int blocks = Blocks[ver], eccLen = EccPerBlock[ver], raw = RawDataModules(ver) / 8;
        int shortBlocks = blocks - raw % blocks, shortLen = raw / blocks;
        var divisor = ReedSolomonDivisor(eccLen);
        var all = new List<byte[]>();
        for (int i = 0, k = 0; i < blocks; i++)
        {
            int len = shortLen - eccLen + (i < shortBlocks ? 0 : 1);
            var dat = data.Skip(k).Take(len).ToArray();
            k += len;
            var ecc = ReedSolomonRemainder(dat, divisor);
            var block = new List<byte>(dat);
            if (i < shortBlocks) block.Add(0);
            block.AddRange(ecc);
            all.Add(block.ToArray());
        }
        var result = new List<byte>(raw);
        for (int i = 0; i < all[0].Length; i++)
            for (int j = 0; j < all.Count; j++)
                if (i != shortLen - eccLen || j >= shortBlocks) result.Add(all[j][i]);
        return result.ToArray();
    }

    public static byte[] ReedSolomonDivisor(int degree)
    {
        var result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree) result[j] ^= result[j + 1];
            }
            root = Multiply(root, 0x02);
        }
        return result;
    }

    public static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        var result = new byte[divisor.Length];
        foreach (var b in data)
        {
            int factor = b ^ result[0];
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (int i = 0; i < result.Length; i++) result[i] ^= Multiply(divisor[i], factor);
        }
        return result;
    }

    private static byte Multiply(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }
        return (byte)z;
    }

    private void Set(int x, int y, bool dark) { _dark[y, x] = dark; _function[y, x] = true; }

    private void DrawFunctionPatterns()
    {
        for (int i = 0; i < Size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        DrawFinder(3, 3); DrawFinder(Size - 4, 3); DrawFinder(3, Size - 4);
        var align = AlignmentPositions();
        int n = align.Length;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                if (!(i == 0 && j == 0 || i == 0 && j == n - 1 || i == n - 1 && j == 0)) DrawAlignment(align[i], align[j]);
        DrawFormatBits(0);
        DrawVersion();
    }

    private void DrawFinder(int x, int y)
    {
        for (int dy = -4; dy <= 4; dy++)
            for (int dx = -4; dx <= 4; dx++)
            {
                int dist = Math.Max(Math.Abs(dx), Math.Abs(dy)), xx = x + dx, yy = y + dy;
                if (xx >= 0 && xx < Size && yy >= 0 && yy < Size) Set(xx, yy, dist != 2 && dist != 4);
            }
    }

    private void DrawAlignment(int x, int y)
    {
        for (int dy = -2; dy <= 2; dy++)
            for (int dx = -2; dx <= 2; dx++) Set(x + dx, y + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
    }

    public int[] AlignmentPositions()
    {
        if (Version == 1) return Array.Empty<int>();
        int n = Version / 7 + 2;
        int step = (Version * 8 + n * 3 + 5) / (n * 4 - 4) * 2;
        var result = new int[n];
        result[0] = 6;
        for (int i = n - 1, pos = Size - 7; i >= 1; i--, pos -= step) result[i] = pos;
        return result;
    }

    /// <summary>The 15 format bits for level M and a mask (BCH code, then the fixed XOR).</summary>
    public static int FormatBits(int mask)
    {
        int data = (0 << 3) | mask;   // level M's two bits are 00
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        return ((data << 10) | rem) ^ 0x5412;
    }

    private void DrawFormatBits(int mask)
    {
        int bits = FormatBits(mask);
        bool Bit(int i) => ((bits >> i) & 1) != 0;
        for (int i = 0; i <= 5; i++) Set(8, i, Bit(i));
        Set(8, 7, Bit(6)); Set(8, 8, Bit(7)); Set(7, 8, Bit(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, Bit(i));
        for (int i = 0; i < 8; i++) Set(Size - 1 - i, 8, Bit(i));
        for (int i = 8; i < 15; i++) Set(8, Size - 15 + i, Bit(i));
        Set(8, Size - 8, true);   // the dark module
    }

    private void DrawVersion()
    {
        if (Version < 7) return;
        int rem = Version;
        for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
        int bits = (Version << 12) | rem;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = Size - 11 + i % 3, b = i / 3;
            Set(a, b, bit); Set(b, a, bit);
        }
    }

    private void DrawCodewords(byte[] data)
    {
        int i = 0;
        for (int right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < Size; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? Size - 1 - vert : vert;
                    if (!_function[y, x] && i < data.Length * 8)
                    {
                        _dark[y, x] = ((data[i >> 3] >> (7 - (i & 7))) & 1) != 0;
                        i++;
                    }
                }
        }
    }

    private void ApplyMask(int mask)
    {
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                if (_function[y, x]) continue;
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                };
                _dark[y, x] ^= invert;
            }
    }

    /// <summary>The standard penalty: runs of five or more, 2x2 blocks, finder-like patterns, and the dark share.</summary>
    private int Penalty()
    {
        int result = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int a = 0; a < Size; a++)
            {
                int run = 0; bool last = false;
                var line = new bool[Size];
                for (int b = 0; b < Size; b++)
                {
                    bool c = pass == 0 ? _dark[a, b] : _dark[b, a];
                    line[b] = c;
                    if (b > 0 && c == last) { run++; if (run == 5) result += 3; else if (run > 5) result++; }
                    else run = 1;
                    last = c;
                }
                for (int b = 0; b + 7 <= Size; b++)
                {
                    if (line[b] && !line[b + 1] && line[b + 2] && line[b + 3] && line[b + 4] && !line[b + 5] && line[b + 6])
                    {
                        bool before = b >= 4 && !line[b - 1] && !line[b - 2] && !line[b - 3] && !line[b - 4];
                        bool after = b + 11 <= Size && !line[b + 7] && !line[b + 8] && !line[b + 9] && !line[b + 10];
                        if (before || after) result += 40;
                    }
                }
            }
        for (int y = 0; y < Size - 1; y++)
            for (int x = 0; x < Size - 1; x++)
            {
                bool c = _dark[y, x];
                if (c == _dark[y, x + 1] && c == _dark[y + 1, x] && c == _dark[y + 1, x + 1]) result += 3;
            }
        int dark = 0;
        foreach (var d in _dark) if (d) dark++;
        int total = Size * Size;
        int k = (Math.Abs(dark * 20 - total * 10) + total - 1) / total - 1;
        result += Math.Max(0, k) * 10;
        return result;
    }
}
