using BetterRDP.Core.Models;

namespace BetterRDP.Core.Tests;

public sealed class RdpUserStatusTests
{
    [Fact]
    public void Enabled_local_account_marks_unconfirmed_password_as_unavailable()
    {
        var user = new RdpUser(@"HOST\anna");

        Assert.Equal("Enabled", user.StateText);
        Assert.Equal(RdpUserStatus.Unavailable, RdpUserStatus.PasswordText(user));
        Assert.Equal($"User · Enabled · password: {RdpUserStatus.Unavailable}", user.StatusHint);
        Assert.Equal("User", user.RoleText);
        Assert.Equal("anna", user.DisplayName);
        Assert.Equal("An", user.Initials);
        Assert.Empty(user.WarningText);
        Assert.False(user.HasWarnings);
        Assert.True(user.CanManagePassword);
    }

    [Fact]
    public void Disabled_account_reports_a_warning()
    {
        var user = new RdpUser(@"HOST\anna", IsEnabled: false);

        Assert.Equal("Disabled", user.StateText);
        Assert.Contains("disabled", user.WarningText, StringComparison.OrdinalIgnoreCase);
        Assert.True(user.HasWarnings);
    }

    [Fact]
    public void Locked_out_account_wins_over_disabled_in_state()
    {
        var user = new RdpUser(@"HOST\anna", IsEnabled: false, IsLockedOut: true);

        Assert.Equal("Locked", user.StateText);
        Assert.Contains("locked", user.WarningText, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Expired_password_is_reported()
    {
        var user = new RdpUser(@"HOST\anna", PasswordExpired: true);

        Assert.Equal("password expired", RdpUserStatus.PasswordText(user));
        Assert.Contains("password expired", user.StatusHint);
        Assert.Contains("Password expired", user.WarningText);
    }

    [Fact]
    public void Never_expiring_password_is_shown_in_status_only()
    {
        var user = new RdpUser(@"HOST\anna", PasswordNeverExpires: true);

        Assert.Equal("password never expires", RdpUserStatus.PasswordText(user));
        Assert.Contains("never expires", user.StatusHint);
        Assert.Empty(user.WarningText);
    }

    [Fact]
    public void Dont_expire_flag_wins_over_expired_flag_in_password_text()
    {
        // Mirrors host Describe: UF_PASSWORD_EXPIRED is ignored when UF_DONT_EXPIRE_PASSWD is set.
        var user = new RdpUser(@"HOST\anna", PasswordExpired: true, PasswordNeverExpires: true);

        Assert.Equal("password never expires", RdpUserStatus.PasswordText(user));
        Assert.DoesNotContain("expired", RdpUserStatus.PasswordText(user), StringComparison.OrdinalIgnoreCase);
        Assert.Empty(user.WarningText);
    }

    [Fact]
    public void Unknown_status_uses_unavailable_and_has_no_warnings()
    {
        var nestedGroup = new RdpUser("Administrators", IsStatusKnown: false);

        Assert.Equal(RdpUserStatus.Unavailable, nestedGroup.StateText);
        Assert.Equal(RdpUserStatus.Unavailable, nestedGroup.StatusHint);
        Assert.Equal(RdpUserStatus.Unavailable, RdpUserStatus.PasswordText(nestedGroup));
        Assert.Empty(nestedGroup.WarningText);
        Assert.False(nestedGroup.HasWarnings);
    }

    [Fact]
    public void Domain_account_cannot_manage_password_and_marks_it_unavailable()
    {
        var user = new RdpUser(@"CONTOSO\anna", IsLocal: false, IsStatusKnown: false);

        Assert.Equal("Domain account", user.StateText);
        Assert.Equal(RdpUserStatus.Unavailable, RdpUserStatus.PasswordText(user));
        Assert.Contains(RdpUserStatus.Unavailable, user.StatusHint);
        Assert.Empty(user.WarningText);
        Assert.False(user.CanManagePassword);
    }

    [Fact]
    public void Administrator_role_is_labeled()
    {
        var user = new RdpUser(@"HOST\boss", AccessLevel: RdpAccessLevel.Administrator);

        Assert.Equal("Administrator", user.RoleText);
        Assert.Contains("Administrator", user.StatusHint);
        Assert.Contains("Administrators", user.RoleDescription);
    }

    [Fact]
    public void Filter_matches_name_account_and_role()
    {
        var users = new[]
        {
            new RdpUser(@"HOST\anna"),
            new RdpUser(@"HOST\boss", AccessLevel: RdpAccessLevel.Administrator),
            new RdpUser(@"CONTOSO\ola", IsLocal: false, IsStatusKnown: false)
        };

        Assert.Single(RdpUserStatus.Filter(users, "ann"));
        Assert.Single(RdpUserStatus.Filter(users, "Administrator"));
        Assert.Single(RdpUserStatus.Filter(users, @"CONTOSO\ola"));
        Assert.Empty(RdpUserStatus.Filter(users, "xyz"));
        Assert.Equal(3, RdpUserStatus.Filter(users, " ").Count);
    }

    [Theory]
    [InlineData("anna", "An")]
    [InlineData("jan.kowalski", "JK")]
    [InlineData("a", "A")]
    public void Initials_use_display_name(string account, string expected)
        => Assert.Equal(expected, RdpUserStatus.Initials(account));
}
