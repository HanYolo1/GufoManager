using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace GufoManager.App.Services;

/// <summary>
/// 0.49.0: Undo instead of a confirmation, for changes that can be taken back exactly (deleting or changing a profile,
/// resetting a server's options, clearing usage, removing an engine or a managed server). The change happens at once;
/// a bar at the bottom says what changed, with Undo (or Ctrl+Z) for 15 seconds. Deleting files, downloads, starts and
/// stops still ask first. Both the change and its undo are written to Activity. Settings, "Ask before changes that can
/// be undone" brings the questions back.
/// </summary>
public sealed partial class UndoBar : ObservableObject
{
    public static UndoBar Instance { get; } = new();

    public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(15);

    [ObservableProperty] private string _text = "";
    [ObservableProperty] private bool _isShown;

    /// <summary>Writes a line to Activity (set by the main view model).</summary>
    public Action<string>? Record { get; set; }
    /// <summary>Whether to ask first instead (Settings).</summary>
    public Func<bool>? AskFirst { get; set; }

    private Func<Task<bool>>? _undo;
    private bool _automatic;
    private DispatcherTimer? _timer;

    /// <summary>
    /// Before a reversible change: true to go ahead. Asks only when the user wants questions back; otherwise the change
    /// goes ahead and <see cref="Offer"/> follows it.
    /// </summary>
    public bool Proceed(string question, string title) => AskFirst?.Invoke() != true || Shell.Confirm(question, title);

    /// <summary>After a reversible change: says what changed, with Undo. A newer change replaces an older offer.</summary>
    public void Offer(string done, Action undo) => Offer(done, () => { undo(); return true; });

    /// <summary>
    /// The same, for an undo that can decline (it returns false after saying why): "Undone" is recorded only when it
    /// returns true. <paramref name="automatic"/> offers (a rule's switch) never replace one the user is still waiting on.
    /// </summary>
    public void Offer(string done, Func<bool> undo, bool automatic = false) => Offer(done, () => Task.FromResult(undo()), automatic);

    /// <summary>The same, for an undo that has to wait (switching servers back): "Undone" is recorded once it's done.</summary>
    public void Offer(string done, Func<Task<bool>> undo, bool automatic = false)
    {
        if (automatic && IsShown && !_automatic)
        {
            Record?.Invoke(done.TrimEnd('.'));
            return;
        }
        _automatic = automatic;
        _undo = undo;
        Text = done;
        IsShown = true;
        Record?.Invoke(done.TrimEnd('.'));
        _timer ??= NewTimer();
        _timer.Stop();
        _timer.Start();
    }

    private DispatcherTimer NewTimer()
    {
        var t = new DispatcherTimer { Interval = ShowFor };
        t.Tick += (_, _) => Dismiss();
        return t;
    }

    [RelayCommand]
    public async Task Undo()
    {
        if (_undo is not { } undo) return;
        var what = Text.TrimEnd('.');
        Dismiss();
        try
        {
            if (await undo()) Record?.Invoke("Undone: " + what);
            else Record?.Invoke("Not undone: " + what);
        }
        catch (Exception e) { Shell.Error("Couldn't undo it: " + e.Message); }
    }

    /// <summary>Undo from a key or Ctrl+K (the same as the bar's button).</summary>
    public void UndoNow() => UndoCommand.Execute(null);

    /// <summary>U2: while the pointer is on the bar or the keyboard is in it, it stays (the 15 s start again after).</summary>
    public void Hold(bool held)
    {
        if (_timer is null || !IsShown) return;
        _timer.Stop();
        if (!held) _timer.Start();
    }

    [RelayCommand]
    public void Dismiss()
    {
        _timer?.Stop();
        _undo = null;
        IsShown = false;
    }
}
