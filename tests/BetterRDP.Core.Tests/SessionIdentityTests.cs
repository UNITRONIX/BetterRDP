using BetterRDP.Core.Sessions;

namespace BetterRDP.Core.Tests;

public sealed class SessionIdentityTests
{
    [Theory]
    [InlineData("anna", "anna", null, true)]
    [InlineData(" ANNA ", "anna", "  ", true)]
    [InlineData("CONTOSO\\anna", "anna", "CONTOSO", true)]
    [InlineData("contoso\\ANNA", "anna", "CONTOSO", true)]
    [InlineData("CONTOSO\\anna", "anna", null, true)]
    [InlineData("anna@contoso.com", "anna", "CONTOSO", true)]
    [InlineData("NT AUTHORITY\\SYSTEM", "system", null, true)]
    [InlineData(".\\local", "local", "HOST", true)]
    [InlineData("CONTOSO\\anna@contoso.com", "anna", "CONTOSO", true)]
    [InlineData("OTHER\\anna", "anna", "CONTOSO", false)]
    [InlineData("CONTOSO\\anna", "bo", "CONTOSO", false)]
    [InlineData("", "anna", "CONTOSO", false)]
    [InlineData("anna", "", null, false)]
    [InlineData(null, "anna", null, false)]
    public void Matches_compares_names_the_way_an_operator_types_them(
        string? listed,
        string? userName,
        string? domain,
        bool expected)
    {
        Assert.Equal(expected, SessionIdentity.Matches(listed, userName, domain));
    }

    [Theory]
    [InlineData("CONTOSO\\anna", "CONTOSO\\anna")]
    [InlineData("contoso.com\\anna", "CONTOSO\\anna")]
    [InlineData("ANNA@CONTOSO.COM", "CONTOSO\\anna")]
    [InlineData("HOST\\anna", "HOST\\anna")]
    [InlineData(".\\anna", "anna")]
    [InlineData("anna", "anna")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void Normalize_produces_one_canonical_form_for_storage(string? value, string expected)
        => Assert.Equal(expected, SessionIdentity.Normalize(value));
}
