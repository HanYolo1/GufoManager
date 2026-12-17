using GufoManager.Core.Updates;

namespace GufoManager.Tests;

/// <summary>0.59.4: a release file's name from GitHub's API is checked before it becomes a path.</summary>
public class DownloadNameTests
{
    private static readonly string Folder = Path.Combine(Path.GetTempPath(), "gm-downloads");

    [Theory]
    [InlineData("gufo-0.42.0-windows-x64.zip")]
    [InlineData("GufoManager-v0.59.4-setup.exe")]
    public void A_plain_zip_or_exe_name_is_saved_in_the_folder(string name)
    {
        var path = ReleaseDownloader.SafeDownloadPath(Folder, name);
        Assert.Equal(Path.Combine(Path.GetFullPath(Folder), name), path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData("../evil.exe")]
    [InlineData("..\\evil.exe")]
    [InlineData("sub/gufo.zip")]
    [InlineData("sub\\gufo.zip")]
    [InlineData("C:\\Windows\\evil.exe")]
    [InlineData("gufo..zip")]
    [InlineData("gufo.zip.")]
    [InlineData(" gufo.zip")]
    [InlineData("gufo.dll")]
    [InlineData("gufo.zip:stream")]
    [InlineData("gufo?.zip")]
    public void Anything_else_is_refused(string name)
    {
        var e = Assert.Throws<InvalidDataException>(() => ReleaseDownloader.SafeDownloadPath(Folder, name));
        Assert.Contains("wasn't downloaded", e.Message);
    }
}
