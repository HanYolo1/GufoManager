using System.Net;
using GufoManager.Core.Mcp;
using GufoManager.Core.Util;
using Xunit;

namespace GufoManager.Tests;

/// <summary>0.62.2: the shared redaction step and IP helpers.</summary>
public class SharedHelpersTests
{
    [Fact]
    public void Both_redactions_cover_every_way_a_profile_path_is_written()
    {
        const string home = @"C:\Users\John Smith", user = "jsmith";
        var forms = new[] { @"C:\Users\John Smith\x.gguf", "C:/Users/John Smith/x.gguf", @"{""p"":""C:\\Users\\John Smith\\x.gguf""}" };
        foreach (var f in forms)
        {
            Assert.DoesNotContain("John", Diagnostics.Redact(f, home, user));
            Assert.DoesNotContain("John", McpRedact.Text(f, home, user));
        }
        Assert.Equal("<user> ran it", Diagnostics.ProfileAndUser("jsmith ran it", home, user, "%USERPROFILE%"));
    }

    [Fact]
    public void Ip_helpers()
    {
        Assert.Equal(IPAddress.Parse("192.168.1.9"), IPAddress.Parse("::ffff:192.168.1.9").Normalize());
        Assert.Equal(IPAddress.Parse("::1"), IPAddress.Parse("::1").Normalize());
        Assert.True(Ip.TryParseStrict("192.168.1.9", out _));
        Assert.True(Ip.TryParseStrict("2001:db8::1", out _));
        Assert.False(Ip.TryParseStrict("10.1", out _));
        Assert.False(Ip.TryParseStrict("167772161", out _));
        Assert.False(Ip.TryParseStrict("pc-name", out _));
    }
}
