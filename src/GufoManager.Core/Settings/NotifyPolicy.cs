namespace GufoManager.Core.Settings;

/// <summary>
/// Which notifications show: all (default); with notifications off, only problems (a server stopping by itself,
/// keeps stopping, couldn't start); or none at all.
/// </summary>
public static class NotifyPolicy
{
    public static bool Shows(AppSettings s, bool problem) => s.ShowNotifications || problem && !s.HideProblemNotices;

    public static string Describe(AppSettings s) =>
        s.ShowNotifications ? "all" : s.HideProblemNotices ? "none" : "problems only";
}
