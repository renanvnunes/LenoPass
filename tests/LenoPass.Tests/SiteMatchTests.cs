using LenoPass.Services;
using Xunit;

namespace LenoPass.Tests;

public class SiteMatchTests
{
    [Theory]
    [InlineData("https://github.com/login", "https://github.com/session", true)]
    [InlineData("accounts.google.com", "https://mail.google.com/", true)]
    [InlineData("https://www.bb.com.br", "https://internetbanking.bb.com.br/", true)]
    [InlineData("https://github.com", "https://github.com.golpe.io/login", false)]
    [InlineData("https://itau.com.br", "https://bb.com.br", false)]
    [InlineData("https://bb.com.br", "https://com.br", false)]
    [InlineData("https://exemplo.co.uk", "https://outro.co.uk", false)]
    [InlineData("https://comercial-dozzle.ojusf.easypanel.host", "https://monitoring-dozzle.xddvem.easypanel.host", false)]
    [InlineData("https://meu-app.vercel.app/login", "https://meu-app.vercel.app/", true)]
    [InlineData("https://meu-app.vercel.app", "https://outro-app.vercel.app", false)]
    [InlineData("", "https://github.com", false)]
    [InlineData("https://github.com", "chrome://extensions", false)]
    public void Matches(string entry, string page, bool expected) =>
        Assert.Equal(expected, SiteMatch.Matches(entry, page));
}
