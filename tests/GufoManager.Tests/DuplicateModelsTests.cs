using GufoManager.Core.Models;
using GufoManager.Core.Util;

namespace GufoManager.Tests;

/// <summary>0.51.0: the same model file in more than one place.</summary>
public sealed class DuplicateModelsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"dupes-{Guid.NewGuid():N}");

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string File(string folder, string name, byte fill, int sizeMb = 101, int changeAt = -1)
    {
        var dir = Path.Combine(_root, folder);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        var bytes = new byte[sizeMb << 20];
        Array.Fill(bytes, fill);
        if (changeAt >= 0) bytes[changeAt] ^= 0xFF;
        System.IO.File.WriteAllBytes(path, bytes);
        return path;
    }

    private IReadOnlyList<ModelRoot> Roots() => new ModelRoot[]
    {
        new(Path.Combine(_root, "gufo"), "Gufo's models folder", Protected: true),
        new(Path.Combine(_root, "gguf"), "the GGUF folder"),
        new(Path.Combine(_root, "lmstudio"), "LM Studio's models folder"),
    };

    [Fact]
    public void Gufo_s_copy_and_copies_in_use_are_kept_and_only_the_others_offered()
    {
        var gufo = File("gufo", "qwen.gguf", 1);
        var lm = File("lmstudio/a/b", "qwen-copy.gguf", 1);
        var mine = File("gguf", "mine.gguf", 2);
        var mineCopy = File("lmstudio/c", "mine.gguf", 2);
        File("gguf", "different.gguf", 1, changeAt: 70 << 20);   // same size, differs only past the samples: not grouped unless sampled there
        var groups = DuplicateModels.Find(Roots(), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(mineCopy) });

        var q = Assert.Single(groups, g => g.Kept.Path == Path.GetFullPath(gufo));
        Assert.Single(q.Extra, e => e.Path == Path.GetFullPath(lm));
        var m = Assert.Single(groups, g => g.Copies.Any(c => c.Path == Path.GetFullPath(mine)));
        Assert.Equal(Path.GetFullPath(mineCopy), m.Kept.Path);
        Assert.Equal(Path.GetFullPath(mine), Assert.Single(m.Extra).Path);
    }

    [Fact]
    public void A_duplicate_is_deleted_only_when_it_is_still_the_same_byte_for_byte()
    {
        var keep = File("gguf", "x.gguf", 3);
        var same = File("lmstudio", "x.gguf", 3);
        var changed = File("lmstudio", "y.gguf", 3, changeAt: 5);
        Assert.Null(DiskCleanup.Delete(new CleanupItem(DiskCleanup.Duplicates, "x", same, 1, "", keep)));
        Assert.False(System.IO.File.Exists(same));
        Assert.NotNull(DiskCleanup.Delete(new CleanupItem(DiskCleanup.Duplicates, "y", changed, 1, "", keep)));
        Assert.True(System.IO.File.Exists(changed));
        Assert.True(System.IO.File.Exists(keep));
        Assert.False(DuplicateModels.SameBytes(keep, keep));
    }

    [Fact]
    public void Parts_of_a_split_model_in_use_count_as_in_use()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFullPath(@"C:\m\big-00001-of-00003.gguf") };
        Assert.True(DuplicateModels.InUse(@"C:\m\big-00002-of-00003.gguf", set));
        Assert.False(DuplicateModels.InUse(@"C:\other\big-00002-of-00003.gguf", set));
    }

    private static GgufInfo Info(string arch, int layers, int fileType, string basename) =>
        new(arch, basename + " Instruct", layers, 256, 262144, 0, fileType, new Dictionary<string, double>(),
            new Dictionary<string, string> { ["general.basename"] = basename }, 4096);

    [Fact]
    public void The_same_model_in_two_quants_is_listed_for_information()
    {
        var q8 = File("gguf", "qwen-q8.gguf", 1, sizeMb: 110);
        var ud = File("gufo/qwen", "model.gguf", 1, sizeMb: 120);
        File("lmstudio", "other.gguf", 1, sizeMb: 105);
        var infos = new Dictionary<string, GgufInfo>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.GetFullPath(q8)] = Info("qwen4moe", 40, 7, "Qwen4-35B-A3B"),
            [Path.GetFullPath(ud)] = Info("qwen4moe", 40, 15, "Qwen4-35B-A3B"),
        };
        var groups = DuplicateModels.Variants(Roots(), p => p.Contains("gufo", StringComparison.OrdinalIgnoreCase) ? "Text server" : null,
            p => infos.TryGetValue(p, out var i) ? i : Info("llama", 32, 7, "Other"));
        var g = Assert.Single(groups);
        Assert.Equal(2, g.Variants.Count);
        Assert.Equal(Path.GetFullPath(ud), g.Variants[0].Path);
        Assert.Equal("Text server", g.Variants[0].UsedBy);
        Assert.Contains("Qwen4-35B-A3B", g.Model);
        Assert.Contains("not used", Assert.Single(DuplicateModels.Describe(groups)).Text);
    }

    [Fact]
    public void Parts_of_a_split_model_missing_elsewhere_are_never_offered()
    {
        File("gguf", "big-00001-of-00002.gguf", 4);                 // only part 1 here
        File("lmstudio", "big-00001-of-00002.gguf", 4);
        File("lmstudio", "big-00002-of-00002.gguf", 5);
        Assert.Empty(DuplicateModels.Find(Roots(), new HashSet<string>()));
    }

    [Fact]
    public void One_file_reached_through_a_hard_link_is_not_a_duplicate()
    {
        var a = File("gguf", "h.gguf", 6);
        var b = Path.Combine(_root, "lmstudio", "h.gguf");
        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
        if (!CreateHardLink(b, a, IntPtr.Zero)) return;              // file system without hard links
        Assert.Empty(DuplicateModels.Find(Roots(), new HashSet<string>()));
        Assert.False(DuplicateModels.SameBytes(a, b));
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string link, string existing, IntPtr security);
}
