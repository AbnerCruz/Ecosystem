using Hub.Core;

namespace Hub.Tests;

public class AccountStatusTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnconfirmedRemoteSignOutSurvivesLossOfLink(bool verified)
    {
        var text = AccountStatus.Describe(false, verified, AccountStatus.LocalSignOut);
        Assert.Contains("Revogação remota não confirmada.", text);
        Assert.Equal(!verified, text.Contains("Vínculo da Conta Abi indisponível."));
        Assert.DoesNotContain("Sessão ativa.", text);
    }

    [Fact]
    public void UnverifiedLinkStillExplainsTheSignInRestriction()
    {
        var text = AccountStatus.Describe(false, false, "Aguardando retorno do navegador.");
        Assert.Contains("Vínculo da Conta Abi indisponível.", text);
        Assert.DoesNotContain("Aguardando", text);
    }

    [Fact]
    public void UnverifiedLinkDoesNotShowSavedSessionAsActive()
    {
        var text = AccountStatus.Describe(true, false, "Sessão ativa.");
        Assert.Contains("Sessão guardada neste aparelho.", text);
        Assert.DoesNotContain("Sessão ativa.", text);
    }
}
