using System.Text.Json;
using GufoManager.Core.Settings;
using Xunit;

namespace GufoManager.Tests;

public class ModelNicknamesTests
{
    [Fact]
    public void Set_and_read_back_whatever_the_case_or_slashes()
    {
        var s = new AppSettings();
        ModelNicknames.Set(s, @"D:\Models\Qwen4-35B-A3B-TBrill-2.0-200x-Q8_0.gguf", "  TBrill 2.0 Q8 ");
        Assert.Equal("TBrill 2.0 Q8", ModelNicknames.For(s, "d:/models/qwen4-35b-a3b-tbrill-2.0-200x-q8_0.gguf"));
        Assert.Null(ModelNicknames.For(s, "qwen4-35b-a3b-q8"));
        Assert.Null(ModelNicknames.For(s, ""));
    }

    [Fact]
    public void Empty_removes_it_and_long_ones_are_cut()
    {
        var s = new AppSettings();
        ModelNicknames.Set(s, "qwen4-35b-a3b-q8", new string('x', 80));
        Assert.Equal(ModelNicknames.MaxLength, ModelNicknames.For(s, "qwen4-35b-a3b-q8")!.Length);
        ModelNicknames.Set(s, "qwen4-35b-a3b-q8", "   ");
        Assert.Null(ModelNicknames.For(s, "qwen4-35b-a3b-q8"));
        Assert.Empty(s.ModelNicknames);
    }

    [Fact]
    public void Travels_in_the_move_to_a_new_PC_file()
    {
        var s = new AppSettings();
        ModelNicknames.Set(s, "qwen4-35b-a3b-q8", "Main Q8");
        var back = JsonSerializer.Deserialize<AppSettings>(SettingsTransfer.Export(s), SettingsStore.Json)!;
        Assert.Equal("Main Q8", ModelNicknames.For(back, "qwen4-35b-a3b-q8"));
    }
}
