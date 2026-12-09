using CommunityToolkit.Mvvm.Input;
using GufoManager.Core.Gufo;

namespace GufoManager.App.ViewModels;

/// <summary>
/// 0.29.0: a note on the server's card when Gufo pins newer files for its model, or when it runs an experimental model
/// that Gufo's catalog now has its own build of, with a button that takes it to the Models page.
/// </summary>
public sealed partial class ServerViewModel
{
    public ModelNotice? ModelNotice => _host.ModelNoticeFor(Profile.Model);
    public bool HasModelNotice => ModelNotice is not null;
    public string ModelNoticeText => ModelNotice?.Text ?? "";
    public string ModelNoticeAction => ModelNotice?.Action ?? "";
    public string ModelNoticeDetail => ModelNotice?.Detail ?? "";

    [RelayCommand]
    private void ActOnModelNotice() { if (ModelNotice is { } n) _host.ActOn(n); }

    private bool _noticeHooked;
    /// <summary>Redoes the note (the model, the catalog or the list of updates changed).</summary>
    internal void RefreshModelNotice()
    {
        if (!_noticeHooked) { _noticeHooked = true; _host.ModelNoticesChanged += RefreshModelNotice; }
        OnPropertyChanged(nameof(ModelNotice));
        OnPropertyChanged(nameof(HasModelNotice));
        OnPropertyChanged(nameof(ModelNoticeText));
        OnPropertyChanged(nameof(ModelNoticeAction));
        OnPropertyChanged(nameof(ModelNoticeDetail));
    }
}
