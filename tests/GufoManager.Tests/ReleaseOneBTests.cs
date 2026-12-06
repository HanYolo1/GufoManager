using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>Release 1b: the notification setting and the uninstall clean-up.</summary>
public class ReleaseOneBTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gm-own-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string File(string rel, int bytes = 10)
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, new byte[bytes]);
        return p;
    }

    [Fact]
    public void Notifications_off_still_show_problems_unless_those_are_off_too()
    {
        var s = new AppSettings();
        Assert.True(NotifyPolicy.Shows(s, problem: false));
        s.ShowNotifications = false;
        Assert.False(NotifyPolicy.Shows(s, problem: false));
        Assert.True(NotifyPolicy.Shows(s, problem: true));
        Assert.Equal("problems only", NotifyPolicy.Describe(s));
        s.HideProblemNotices = true;
        Assert.False(NotifyPolicy.Shows(s, problem: true));
        Assert.Equal("none", NotifyPolicy.Describe(s));
        s.ShowNotifications = true;   // on: everything shows, whatever the problems box says
        Assert.True(NotifyPolicy.Shows(s, problem: true));
    }

    [Fact]
    public void Clean_up_removes_own_data_but_keeps_models_inside_it()
    {
        // Gufo Manager's data folder holds hand-downloaded GGUF files (its default GGUF folder): those stay.
        var log = File(@"GufoManager\logs\text.log", 100);
        var usage = File(@"GufoManager\usage.json", 50);
        var gguf = File(@"GufoManager\gguf\model.gguf", 1000);
        var cache = File(@"cache\prompt.bin", 400);
        var models = File(@"models\qwen\a.gguf", 5000);
        var folders = new[] { new OwnFolder("data", Path.Combine(_root, "GufoManager")), new OwnFolder("cache", Path.Combine(_root, "cache")) };
        var keep = new[] { Path.Combine(_root, "GufoManager", "gguf"), Path.Combine(_root, "models") };

        Assert.Equal((3, 550L), OwnData.Measure(folders, keep));
        Assert.Empty(OwnData.Remove(folders, keep));

        Assert.False(System.IO.File.Exists(log));
        Assert.False(System.IO.File.Exists(usage));
        Assert.False(Directory.Exists(Path.Combine(_root, "cache")));
        Assert.True(System.IO.File.Exists(gguf));
        Assert.True(System.IO.File.Exists(models));
    }

    [Fact]
    public void A_folder_that_is_protected_itself_is_left_alone()
    {
        var m = File(@"models\a.gguf");
        var folders = new[] { new OwnFolder("cache", Path.Combine(_root, "models")) };   // a prompt cache set to the models folder
        var keep = new[] { Path.Combine(_root, "models") };
        Assert.Equal((0, 0L), OwnData.Measure(folders, keep));
        OwnData.Remove(folders, keep);
        Assert.True(System.IO.File.Exists(m));
    }

    [Fact]
    public void Folders_inside_another_listed_folder_are_listed_once()
    {
        var store = new SettingsStore(Path.Combine(_root, "cfg", "settings.json"));
        var s = new AppSettings { LogDir = Path.Combine(store.Machine.AppData, "logs"), CacheDir = Path.Combine(_root, "cache"), ModelsDir = Path.Combine(_root, "models") };
        var f = OwnData.Folders(store, s);
        Assert.DoesNotContain(f, x => x.What == "Server logs");   // inside the data folder
        Assert.Contains(f, x => x.What == "Prompt cache" && x.Path == OwnData.Norm(Path.Combine(_root, "cache")));
        Assert.Contains(f, x => x.What == "Settings" && x.Path == OwnData.Norm(Path.Combine(_root, "cfg")));
        Assert.Contains(OwnData.Norm(s.ModelsDir), OwnData.Protected(s));
    }
}
