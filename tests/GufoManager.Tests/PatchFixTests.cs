using GufoManager.Core.Servers;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.34.1: fixes from the code review of 0.33.0.</summary>
public class PatchFixTests
{
    [Fact]
    public void Launch_line_quotes_paths_with_spaces_and_redirects_to_the_log()
    {
        var cmd = CmdLaunch.Arguments(@"C:\Gufo\gufo.exe", "serve --port 8080 llm qwen", @"C:\llm\logs\text.log");
        Assert.Equal("/d /s /c \"C:\\Gufo\\gufo.exe serve --port 8080 llm qwen < nul >> C:\\llm\\logs\\text.log 2>&1\"", cmd);
        Assert.Contains("\"C:\\Program Files\\Gufo\\gufo.exe\" serve", CmdLaunch.Arguments(@"C:\Program Files\Gufo\gufo.exe", "serve", @"C:\logs\a.log"));
    }

    [Theory]
    [InlineData(@"C:\Gufo\gufo.exe", "serve & calc", @"C:\logs\a.log")]
    [InlineData(@"C:\Gufo\gufo.exe", "serve %PATH%", @"C:\logs\a.log")]
    [InlineData(@"C:\100%\gufo.exe", "serve", @"C:\logs\a.log")]
    [InlineData(@"C:\Gufo\gufo.exe", "serve", "C:\\logs\\a\".log")]
    [InlineData(@"C:\Gufo\gufo.exe", "serve", @"C:\%TEMP%\a.log")]
    public void Unsafe_arguments_or_paths_give_no_launch_line(string exe, string args, string log) =>
        Assert.Null(CmdLaunch.Arguments(exe, args, log));

    [Fact]
    public void A_path_with_an_ampersand_is_fine_inside_quotes() =>
        Assert.NotNull(CmdLaunch.Arguments(@"C:\Tools & Stuff\gufo.exe", "serve", @"C:\logs\a.log"));

    [Fact]
    public void Atomic_write_replaces_the_file_and_leaves_no_temporary()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gufo-atomic-" + Guid.NewGuid().ToString("N")[..8]);
        var file = Path.Combine(dir, "sub", "data.json");
        try
        {
            AtomicFile.WriteAllText(file, "one");
            AtomicFile.WriteAllText(file, "two");
            Assert.Equal("two", File.ReadAllText(file));
            Assert.False(File.Exists(file + ".tmp"));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Eval_questions_path_is_under_program_files_x86()
    {
        var x86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        Assert.StartsWith(x86, QualityCheck.ExpectedDataPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(@"gufo\share\gufo\eval\antirez-ds4.json", QualityCheck.ExpectedDataPath, StringComparison.OrdinalIgnoreCase);
    }
}
