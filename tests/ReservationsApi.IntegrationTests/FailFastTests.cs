namespace ReservationsApi.IntegrationTests;

// Yapılandırma hatası açılışta patlamalı; ilk rezervasyonda 500 olarak ortaya çıkmamalı.
[Collection("db")]
public class FailFastTests(ApiFixture fx)
{
    [Theory]
    [InlineData("bozuk")]
    [InlineData("")]
    public void Bozuk_MailService_BaseUrl_ile_uygulama_acilmaz(string url)
    {
        using var factory = new ApiFactory(fx.ConnectionString, url, new FakeMailHandler());
        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("MailService__BaseUrl", ex.Message);
    }
}
