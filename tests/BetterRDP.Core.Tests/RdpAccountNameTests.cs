using BetterRDP.Core.Models;

namespace BetterRDP.Core.Tests;

public sealed class RdpAccountNameTests
{
    [Theory]
    [InlineData("CONTOSO\\anna", "PC1", true)]
    [InlineData("anna@contoso.com", "PC1", true)]
    [InlineData("anna", "PC1", false)]
    [InlineData(".\\anna", "PC1", false)]
    [InlineData("PC1\\anna", "PC1", false)]
    public void LooksLikeForeignDomain(string account, string machine, bool expected)
        => Assert.Equal(expected, RdpAccountName.LooksLikeForeignDomain(account, machine));
}
