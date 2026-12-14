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
        Assert.Equal(Path.GetFullPath(lm), Assert.Single(q.Extra.Where(e => e.Path == Path.GetFullPath(lm))).Path);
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
}
