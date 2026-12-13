using CommunityToolkit.Mvvm.ComponentModel;
using GufoManager.Core.Gufo;
using GufoManager.Core.Servers;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.37.0: "Run on the NPU" for speech, voice and embedding servers whose model Gufo can run on the XDNA NPU (its
/// --npu), so they leave the GPU's memory and bandwidth to the text server. Shown only where the installed Gufo's
/// help lists --npu for the model; Gufo's own NPU check is shown under it.
/// </summary>
public sealed partial class ServerViewModel
{
    [ObservableProperty] private bool _npu;
    [ObservableProperty] private string _npuStatus = "";
    [ObservableProperty] private bool _npuProblem;

    partial void OnNpuChanged(bool value) { OnPropertyChanged(nameof(RunOnIndex)); Save(); }

    /// <summary>The choices for "Runs on", in <see cref="RunOnIndex"/> order.</summary>
    public IReadOnlyList<string> RunOnChoices { get; } = new[] { "GPU (Gufo's default)", "NPU (Ryzen AI)" };

    /// <summary>0 = GPU, 1 = NPU.</summary>
    public int RunOnIndex { get => Npu ? 1 : 0; set => Npu = value == 1; }

    /// <summary>The switch shows for a Gufo server whose model the installed Gufo can run on the NPU.</summary>
    public bool ShowNpu => ServerArgs.CanRunOnNpu(Profile);

    /// <summary>Gufo's NPU check, run once per Gufo Manager session (it takes a few seconds).</summary>
    private static Task<NpuState?>? s_npuCheck;

    /// <summary>Called when Gufo's help has been read or the model changed: shows or hides the switch.</summary>
    public void NpuChanged()
    {
        OnPropertyChanged(nameof(ShowNpu));
        if (ShowNpu && NpuStatus.Length == 0) _ = LoadNpuStatusAsync();
    }

    private async Task LoadNpuStatusAsync()
    {
        NpuStatus = "Checking the NPU...";
        s_npuCheck ??= RunNpuCheckAsync(_host.Cli);
        var state = await s_npuCheck;
        if (state is null) { s_npuCheck = null; NpuStatus = "Gufo's NPU check didn't answer; the switch still works if the NPU driver is installed."; NpuProblem = false; return; }
        NpuProblem = !state.Ok;
        NpuStatus = state.Ok
            ? $"Gufo's NPU check: {state.Text}."
            : $"Gufo's NPU check failed: {state.Text}. The server may not start on the NPU; choose GPU instead.";
    }

    private static async Task<NpuState?> RunNpuCheckAsync(GufoCli cli)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var r = await cli.RunAsync(NpuCheck.Command, null, cts.Token);
            return NpuCheck.Parse(r.Output);
        }
        catch (Exception e) when (e is OperationCanceledException or InvalidOperationException or IOException or System.ComponentModel.Win32Exception) { return null; }
    }
}
