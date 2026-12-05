using GufoManager.Core.Gufo;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

public class ReviewFixTests
{
    [Fact]
    public void A_new_server_has_no_model_until_one_is_picked() =>
        Assert.Equal("", SettingsStore.DefaultTextServer().Model);

    [Fact]
    public void The_hardware_message_quotes_what_gufo_requires()
    {
        const string diagnose = "=== Compatibility Verdict: [unsupported] ===\n\n  - gpu [unsupported]\n      Detected   : gfx1100\n      Required   : gfx1151 or gfx1200\n\n--- Checks ---\n";
        var msg = HardwareCheck.ProblemFrom(diagnose)!;
        Assert.Contains("needs gfx1151 or gfx1200", msg);
        Assert.DoesNotContain("Strix Halo", msg);   // the fixed wording isn't added when Gufo says what it needs
    }

    [Fact]
    public void The_fixed_hardware_wording_is_only_a_fallback() =>
        Assert.Contains("Strix Halo", HardwareCheck.ProblemFrom("=== Compatibility Verdict: [unsupported] ===\n")!);

    [Fact]
    public void Gufo_on_the_system_path_is_not_added_to_the_user_path()
    {
        var m = FakePc.Make();
        var s = SettingsStore.CreateDefaults(m, "");
        s.GufoDir = @"C:\Gufo";
        Assert.Contains(EnvironmentSetup.Plan(s, m, userPath: @"C:\Tools", machinePath: @"C:\Windows"), c => c.Name == "PATH");
        Assert.DoesNotContain(EnvironmentSetup.Plan(s, m, userPath: @"C:\Tools", machinePath: @"C:\Windows;C:\Gufo\"), c => c.Name == "PATH");
    }

    [Fact]
    public void A_folder_named_Gufo_with_other_files_gets_a_Gufo_folder_inside()
    {
        var root = Path.Combine(Path.GetTempPath(), "gm-test-" + Guid.NewGuid().ToString("N"));
        var named = Path.Combine(root, "Gufo");
        var installed = Path.Combine(root, "Existing");
        try
        {
            Directory.CreateDirectory(named); File.WriteAllText(Path.Combine(named, "notes.txt"), "x");
            Directory.CreateDirectory(installed); File.WriteAllText(Path.Combine(installed, "gufo.exe"), "");
            Assert.Equal(Path.Combine(named, "Gufo"), GufoLocator.InstallFolderFor(named));
            Assert.Equal(installed, GufoLocator.InstallFolderFor(installed));   // already a Gufo folder
        }
        finally { Directory.Delete(root, true); }
    }
}
