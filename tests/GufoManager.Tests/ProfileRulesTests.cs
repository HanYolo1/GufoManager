using GufoManager.Core.Servers;
using GufoManager.Core.Settings;

namespace GufoManager.Tests;

/// <summary>0.53.0: profile rules by time or power.</summary>
public sealed class ProfileRulesTests
{
    private static readonly TaskProfile Coding = new() { Id = "c", Name = "Coding" };
    private static readonly TaskProfile Chat = new() { Id = "h", Name = "Chat" };

    [Fact]
    public void A_time_window_applies_inside_it_including_past_midnight_and_on_its_days()
    {
        var work = new ProfileRule { ProfileId = "c", From = "9:00", To = "18:00", Days = ProfileRules.Weekdays.ToList() };
        Assert.True(ProfileRules.Applies(work, new DateTime(2026, 12, 14, 9, 0, 0), null));    // Monday
        Assert.False(ProfileRules.Applies(work, new DateTime(2026, 12, 14, 18, 0, 0), null));
        Assert.False(ProfileRules.Applies(work, new DateTime(2026, 12, 13, 10, 0, 0), null));  // Sunday
        var night = new ProfileRule { ProfileId = "h", From = "22:00", To = "07:00", Days = new() { DayOfWeek.Friday } };
        Assert.True(ProfileRules.Applies(night, new DateTime(2026, 12, 19, 2, 0, 0), null));   // Saturday 2:00, Friday's night
        Assert.False(ProfileRules.Applies(night, new DateTime(2026, 12, 20, 2, 0, 0), null));
        Assert.False(ProfileRules.Applies(new ProfileRule { From = "9:00", To = "9:00" }, DateTime.Today.AddHours(9), null));
        Assert.Equal("from 9:00 to 18:00 on weekdays", ProfileRules.Describe(work));
    }

    [Fact]
    public void A_rule_counts_once_when_it_starts_and_power_rules_need_windows_to_say()
    {
        var rules = new List<ProfileRule> { new() { Id = "b", ProfileId = "h", When = RuleWhen.OnBattery }, new() { Id = "gone", ProfileId = "x", When = RuleWhen.PluggedIn } };
        var active = new HashSet<string>();
        var now = DateTime.Now;
        Assert.Null(ProfileRules.Check(rules, new[] { Coding, Chat }, now, null, active));
        Assert.Equal("Chat", ProfileRules.Check(rules, new[] { Coding, Chat }, now, true, active)?.Profile.Name);
        Assert.Null(ProfileRules.Check(rules, new[] { Coding, Chat }, now, true, active));      // still on battery: not again
        Assert.Null(ProfileRules.Check(rules, new[] { Coding, Chat }, now, false, active));     // plugged in: its profile was deleted
        Assert.NotNull(ProfileRules.Check(rules, new[] { Coding, Chat }, now, true, active));   // on battery again
        rules[0].Enabled = false;
        active.Clear();
        Assert.Null(ProfileRules.Check(rules, new[] { Coding, Chat }, now, true, active));
    }

    [Fact]
    public void Loaded_rules_only_suggest_until_allowed_on_this_pc()
    {
        var here = new AppSettings();
        var other = new AppSettings { Layout = Setups.Layout, ProfileRules = { new ProfileRule { ProfileId = "c", SwitchOnItsOwn = true } } };
        Assert.Single(SettingsTransfer.KeptHere(here, other), l => l.Contains("profile rules", StringComparison.Ordinal));
        SettingsTransfer.ApplyInto(here, other);
        Assert.False(Assert.Single(here.ProfileRules).SwitchOnItsOwn);
    }
}
