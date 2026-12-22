using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>Ideas: the QR code for an address on Connect (checked against the standard's worked values).</summary>
public class QrCodeTests
{
    [Fact]
    public void Error_correction_matches_the_worked_example()
    {
        // "HELLO WORLD", version 1-M: its 16 data codewords and their 10 error correction codewords
        byte[] data = { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 };
        var ecc = QrCode.ReedSolomonRemainder(data, QrCode.ReedSolomonDivisor(10));
        Assert.Equal(new byte[] { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 }, ecc);
    }

    [Theory]
    [InlineData(0, "101010000010010")]
    [InlineData(1, "101000100100101")]
    [InlineData(2, "101111001111100")]
    [InlineData(3, "101101101001011")]
    [InlineData(4, "100010111111001")]
    [InlineData(5, "100000011001110")]
    [InlineData(6, "100111110010111")]
    [InlineData(7, "100101010100000")]
    public void Format_bits_match_the_standards_table(int mask, string bits) =>
        Assert.Equal(bits, Convert.ToString(QrCode.FormatBits(mask), 2).PadLeft(15, '0'));

    [Theory]
    [InlineData("http://192.168.1.20:41180/v1", 3)]
    [InlineData("http://a", 1)]
    public void Addresses_get_the_smallest_code(string url, int version)
    {
        var qr = QrCode.Encode(url);
        Assert.Equal(version, qr.Version);
        Assert.Equal(version * 4 + 17, qr.Size);
        Assert.Equal(16, QrCode.DataCodewords(1));
        Assert.Equal(216, QrCode.DataCodewords(10));
    }

    [Fact]
    public void The_fixed_patterns_and_both_format_copies_are_in_place()
    {
        var qr = QrCode.Encode("http://DESKTOP-ABC123:41180/v1/with/a/longer/path/to/need/version/seven/or/more/of/the/code/size/please/thanks");
        Assert.True(qr.Version >= 7);
        int n = qr.Size;
        // Finder corners: dark ring, light ring, dark centre
        foreach (var (cx, cy) in new[] { (3, 3), (n - 4, 3), (3, n - 4) })
        {
            Assert.True(qr[cx, cy]); Assert.True(qr[cx - 3, cy - 3]); Assert.False(qr[cx - 2, cy - 2]);
        }
        for (int i = 8; i < n - 8; i++) { Assert.Equal(i % 2 == 0, qr[6, i]); Assert.Equal(i % 2 == 0, qr[i, 6]); }
        Assert.True(qr[8, n - 8]);
        // Both copies of the format bits say the same, and name the mask picked
        int a = 0, b = 0;
        int[] ax = { 8, 8, 8, 8, 8, 8, 8, 8, 7, 5, 4, 3, 2, 1, 0 }, ay = { 0, 1, 2, 3, 4, 5, 7, 8, 8, 8, 8, 8, 8, 8, 8 };
        for (int i = 0; i < 15; i++) if (qr[ax[i], ay[i]]) a |= 1 << i;
        for (int i = 0; i < 8; i++) if (qr[n - 1 - i, 8]) b |= 1 << i;
        for (int i = 8; i < 15; i++) if (qr[8, n - 15 + i]) b |= 1 << i;
        Assert.Equal(a, b);
        Assert.Equal(QrCode.FormatBits(qr.Mask), a);
        // Version 7's block (bottom left): 000111110010010100
        if (qr.Version == 7)
        {
            int v = 0;
            for (int i = 0; i < 18; i++) if (qr[i / 3, n - 11 + i % 3]) v |= 1 << i;
            Assert.Equal(0x07C94, v);
        }
    }

    [Fact]
    public void Text_too_long_is_refused() =>
        Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('a', 300)));

    /// <summary>
    /// Review: a decode round-trip. A reader written apart from the encoder (its own function-pattern map from the
    /// standard's alignment table, its own GF(256) syndromes) reads each code back: format bits, unmasking, the zig-zag,
    /// de-interleaving, an error check of every block, then the byte-mode text.
    /// </summary>
    [Theory]
    [InlineData("http://a")]
    [InlineData("http://192.168.1.20:41180/v1")]
    [InlineData("http://[fd7a:115c:a1e0:ab12:4843:cd96:6258:b240]:41180/gufo/v1")]
    [InlineData("http://DESKTOP-ABC123:41180/mcp")]
    [InlineData("https://example.test/a/longer/path/that/needs/version/seven/or/more/to/hold/it/all/in/one/code/plus/a/bit/more")]
    public void Codes_read_back_as_their_text(string text)
    {
        var qr = QrCode.Encode(text);
        Assert.Equal(text, Decode(qr));
    }

    [Fact]
    public void The_largest_code_reads_back()
    {
        var text = "http://" + new string('x', 190) + "/end";
        var qr = QrCode.Encode(text);
        Assert.Equal(10, qr.Version);
        Assert.Equal(text, Decode(qr));
    }

    private static string Decode(QrCode qr)
    {
        int n = qr.Size, ver = (n - 17) / 4;
        int f = 0;
        int[] fx = { 8, 8, 8, 8, 8, 8, 8, 8, 7, 5, 4, 3, 2, 1, 0 }, fy = { 0, 1, 2, 3, 4, 5, 7, 8, 8, 8, 8, 8, 8, 8, 8 };
        for (int i = 0; i < 15; i++) if (qr[fx[i], fy[i]]) f |= 1 << i;
        f ^= 0x5412;
        Assert.Equal(0, (f >> 13) & 3);   // level M
        int mask = (f >> 10) & 7;

        var fn = new bool[n, n];
        void Mark(int x0, int y0, int w, int h)
        {
            for (int y = Math.Max(0, y0); y < Math.Min(n, y0 + h); y++)
                for (int x = Math.Max(0, x0); x < Math.Min(n, x0 + w); x++) fn[y, x] = true;
        }
        Mark(0, 0, 9, 9); Mark(n - 8, 0, 8, 9); Mark(0, n - 8, 9, 8);
        for (int i = 0; i < n; i++) { fn[6, i] = true; fn[i, 6] = true; }
        int[][] table = { new int[0], new int[0], new[] { 6, 18 }, new[] { 6, 22 }, new[] { 6, 26 }, new[] { 6, 30 }, new[] { 6, 34 },
                          new[] { 6, 22, 38 }, new[] { 6, 24, 42 }, new[] { 6, 26, 46 }, new[] { 6, 28, 50 } };
        var al = table[ver];
        foreach (var a in al)
            foreach (var b in al)
                if (!(a == 6 && b == 6 || a == 6 && b == al[^1] || a == al[^1] && b == 6)) Mark(a - 2, b - 2, 5, 5);
        if (ver >= 7) { Mark(n - 11, 0, 3, 6); Mark(0, n - 11, 6, 3); }

        bool Masked(int x, int y) => mask switch
        {
            0 => (x + y) % 2 == 0, 1 => y % 2 == 0, 2 => x % 3 == 0, 3 => (x + y) % 3 == 0, 4 => (x / 3 + y / 2) % 2 == 0,
            5 => x * y % 2 + x * y % 3 == 0, 6 => (x * y % 2 + x * y % 3) % 2 == 0, _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
        };
        var bits = new List<int>();
        bool up = true;
        for (int col = n - 1; col > 0; col -= 2)
        {
            if (col == 6) col--;
            for (int k = 0; k < n; k++)
            {
                int y = up ? n - 1 - k : k;
                for (int x = col; x >= col - 1; x--)
                    if (!fn[y, x]) bits.Add((qr[x, y] ? 1 : 0) ^ (Masked(x, y) ? 1 : 0));
            }
            up = !up;
        }
        var cw = new List<int>();
        for (int i = 0; i + 8 <= bits.Count; i += 8) { int v = 0; for (int j = 0; j < 8; j++) v = v << 1 | bits[i + j]; cw.Add(v); }

        int[] eccPer = { 0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26 }, blocksOf = { 0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5 };
        int nb = blocksOf[ver], nec = eccPer[ver], shortLen = cw.Count / nb, nShort = nb - cw.Count % nb;
        var lens = Enumerable.Range(0, nb).Select(i => shortLen - nec + (i < nShort ? 0 : 1)).ToArray();
        var blocks = Enumerable.Range(0, nb).Select(_ => new List<int>()).ToArray();
        int at = 0;
        for (int i = 0; i < lens.Max(); i++) for (int j = 0; j < nb; j++) if (i < lens[j]) blocks[j].Add(cw[at++]);
        for (int i = 0; i < nec; i++) for (int j = 0; j < nb; j++) blocks[j].Add(cw[at++]);

        var exp = new int[512]; var log = new int[256];
        for (int i = 0, x = 1; i < 255; i++) { exp[i] = x; log[x] = i; x <<= 1; if ((x & 0x100) != 0) x ^= 0x11D; }
        for (int i = 255; i < 512; i++) exp[i] = exp[i - 255];
        foreach (var b in blocks)
            for (int i = 0; i < nec; i++)
            {
                int s = 0;
                foreach (var c in b) s = (s == 0 ? 0 : exp[(log[s] + i) % 255]) ^ c;
                Assert.Equal(0, s);   // no errors in any block
            }

        var data = blocks.Select((b, j) => b.Take(lens[j])).SelectMany(x => x).ToList();
        var stream = string.Concat(data.Select(c => Convert.ToString(c, 2).PadLeft(8, '0')));
        Assert.Equal("0100", stream[..4]);   // byte mode
        int countBits = ver < 10 ? 8 : 16;
        int count = Convert.ToInt32(stream.Substring(4, countBits), 2);
        var bytes = Enumerable.Range(0, count).Select(i => Convert.ToByte(stream.Substring(4 + countBits + 8 * i, 8), 2)).ToArray();
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}
