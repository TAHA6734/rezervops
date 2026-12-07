using MailServiceApi.Mail;

namespace MailServiceApi.UnitTests;

public class ReservationMailTests
{
    static ReservationMailRequest Req(string guest = "Ayşe Yılmaz", string hotel = "Boğaz Palas Otel",
        string room = "Deniz Manzaralı Oda", string email = "ayse@example.com", int nights = 3, decimal total = 7500m) =>
        new(42, guest, email, hotel, room, new(2027, 1, 5), new(2027, 1, 8), nights, total);

    // --- Şablon ---

    [Fact]
    public void Sablon_turkce_tarih_ve_tl()
    {
        var (subject, html, text) = ReservationMailTemplate.Build(Req(total: 7500m));

        Assert.Equal("Rezervasyon onayı #42 - Boğaz Palas Otel", subject);
        foreach (var body in new[] { html, text })
        {
            Assert.Contains("5 Ocak 2027", body);    // tr-TR ay adı
            Assert.Contains("8 Ocak 2027", body);
            Assert.Contains("₺7.500,00", body);      // tr-TR para: ₺, binlik nokta, kuruş virgül
        }
    }

    [Fact]
    public void Sablon_kesirli_tutar() =>
        Assert.Contains("₺1.234,50", ReservationMailTemplate.Build(Req(total: 1234.5m)).Html);

    [Fact]
    public void Sablon_kullanici_alanlarini_HtmlEncode_eder()
    {
        var (_, html, text) = ReservationMailTemplate.Build(Req(
            guest: "<script>alert(1)</script>", hotel: "A & B Otel", room: "\"Kral\" <b>"));

        Assert.DoesNotContain("<script>", html);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", html);
        Assert.Contains("A &amp; B Otel", html);
        Assert.Contains("&quot;Kral&quot; &lt;b&gt;", html);
        // Not: HtmlEncode ü/ö/ç gibi (160-255) karakterleri &#252; yapar; tarayıcıda doğru görünür
        // Düz metin HTML değil: aynen kalır
        Assert.Contains("<script>alert(1)</script>", text);
    }

    // --- İstek doğrulama ---

    [Fact]
    public void Gecerli_istek_hata_yok() => Assert.Empty(Req().Validate());

    public static TheoryData<ReservationMailRequest, string> Invalid => new()
    {
        { Req(guest: " "), nameof(ReservationMailRequest.GuestName) },
        { Req(hotel: ""), nameof(ReservationMailRequest.HotelName) },
        { Req(room: ""), nameof(ReservationMailRequest.RoomName) },
        { Req(email: "a@b"), nameof(ReservationMailRequest.Email) },
        { Req() with { CheckOut = new(2027, 1, 5) }, nameof(ReservationMailRequest.CheckOut) },
        { Req(nights: 0), nameof(ReservationMailRequest.Nights) },
        { Req(total: -1m), nameof(ReservationMailRequest.TotalPrice) },
    };

    [Theory, MemberData(nameof(Invalid))]
    public void Gecersiz_alan_tek_hata(ReservationMailRequest req, string field) =>
        Assert.Equal([field], req.Validate().Keys);

    [Fact]
    public void Null_eposta_patlamaz() =>
        Assert.Contains(nameof(ReservationMailRequest.Email), (Req() with { Email = null! }).Validate().Keys);
}
