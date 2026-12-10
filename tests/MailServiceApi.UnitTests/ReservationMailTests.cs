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
    public void Eposta_254_karakter_gecerli() =>
        Assert.Empty(Req(email: new string('a', 64) + "@" + new string('b', 185) + ".com").Validate());

    // Mail servisinde Trim yok: satır sonuyla biten adres MailboxAddress'e ulaşmamalı.
    [Fact]
    public void Eposta_sondaki_satir_sonu_reddedilir() =>
        Assert.Contains(nameof(ReservationMailRequest.Email), Req(email: "a@b.com\n").Validate().Keys);

    [Fact]
    public void Eposta_255_karakter_reddedilir() =>
        Assert.Contains(nameof(ReservationMailRequest.Email),
            Req(email: new string('a', 64) + "@" + new string('b', 186) + ".com").Validate().Keys);

    [Fact]
    public void Uzun_kotu_eposta_hizli_reddedilir()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var keys = Req(email: "a@" + new string('.', 50_000) + "@").Validate().Keys;
        sw.Stop();
        Assert.Contains(nameof(ReservationMailRequest.Email), keys);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms sürdü");
    }

    // Kalıbın kendisi doğrusal mı: uzunluk sınırını atlayıp regex'i doğrudan uzun kötü girdiyle çağırır.
    // (Validate testi 254 sınırında durur; kalıp eski karesel haline dönse bile yeşil kalırdı.)
    [Fact]
    public void EmailRegex_uzun_kotu_girdide_dogrusal()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.DoesNotMatch(ReservationMailRequest.EmailRegex(), "a@" + new string('.', 50_000) + "@");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms sürdü");
    }

    [Fact]
    public void EmailRegex_sondaki_satir_sonunu_kabul_etmez() => Assert.DoesNotMatch(ReservationMailRequest.EmailRegex(), "a@b.com\n");

    // Catch yolunu gerçek kalıbı bozmadan denemek için bilerek timeout'a düşen bir regex: (a+)+ iç içe tekrar.
    [Fact]
    public void SafeIsMatch_timeout_false_doner_istisna_sizmaz()
    {
        var yavas = new System.Text.RegularExpressions.Regex("^(a+)+$",
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var girdi = new string('a', 50) + "!";
        // Önce regex'in gerçekten timeout'a düştüğünü kanıtla (yoksa aşağıdaki kontrol catch yolunu denemiş olmaz)
        Assert.Throws<System.Text.RegularExpressions.RegexMatchTimeoutException>(() => yavas.IsMatch(girdi));
        Assert.False(ReservationMailRequest.SafeIsMatch(yavas, girdi));
    }

    [Fact]
    public void Null_eposta_patlamaz() =>
        Assert.Contains(nameof(ReservationMailRequest.Email), (Req() with { Email = null! }).Validate().Keys);
}
