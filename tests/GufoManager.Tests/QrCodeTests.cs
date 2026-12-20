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
}
