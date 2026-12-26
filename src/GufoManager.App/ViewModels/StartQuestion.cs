using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GufoManager.App.ViewModels;

/// <summary>A question on the Run page about a start an app asked for: start it (stopping these first), or don't.</summary>
public sealed partial class StartQuestion : ObservableObject
{
    private readonly TaskCompletionSource<bool?> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>"Hermes asks for Qwen4 35B".</summary>
    public required string Title { get; init; }
    public required string Reason { get; init; }
    /// <summary>"Start it" or "Stop Gemma and start it".</summary>
    public required string YesText { get; init; }
    /// <summary>"No answer by 14:32: it isn't started."</summary>
    public required string NoAnswerText { get; init; }
    public string YesName => $"{YesText}: {Title}";
    public string NoName => $"Don't start: {Title}";

    [RelayCommand] private void Answer(object? yes) => _answer.TrySetResult(string.Equals(yes as string, "yes", StringComparison.Ordinal));

    /// <summary>True or false as answered; null when nobody did in time.</summary>
    public async Task<bool?> WaitAsync(TimeSpan time, CancellationToken ct)
    {
        try { return await _answer.Task.WaitAsync(time, ct); }
        catch (TimeoutException)
        {
            _answer.TrySetResult(null);   // an answer in this very moment still counts
            return await _answer.Task;
        }
    }
}
