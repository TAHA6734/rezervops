using ReservationsApi.Endpoints;
using ReservationsApi.Models;

namespace ReservationsApi.UnitTests;

// Saf mantık: DB yok, HTTP yok, saat yok ("bugün" parametre). Milisaniyede çalışır.
public class ReservationRulesTests
{
    static readonly DateOnly Today = new(2027, 1, 10);

    static CreateReservationRequest Req(string name = "Ayşe Yılmaz", string email = "ayse@example.com",
        DateOnly? ci = null, DateOnly? co = null) =>
        new(1, name, email, ci ?? Today.AddDays(5), co ?? Today.AddDays(8));

    [Fact]
    public void Validate_gecerli_istek_null_doner() => Assert.Null(ReservationRules.Validate(Req(), Today));

    [Fact]
    public void Validate_bugun_giris_gecerli() =>
        Assert.Null(ReservationRules.Validate(Req(ci: Today, co: Today.AddDays(1)), Today));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_bos_ad(string name) =>
        Assert.Equal("Misafir adı boş olamaz.", ReservationRules.Validate(Req(name: name), Today));

    [Theory]
    [InlineData("")]
    [InlineData("ayse")]
    [InlineData("a@b")]
    [InlineData("ay se@example.com")]
    [InlineData("a@b..c")]
    public void Validate_bozuk_eposta(string email) =>
        Assert.Equal("Geçerli bir e-posta adresi girin.", ReservationRules.Validate(Req(email: email), Today));

    // 254 = RFC 5321 yol sınırı: 64 (yerel) + 1 (@) + 185 + 4 (".com")
    static string Email(int domainLen) => new string('a', 64) + "@" + new string('b', domainLen) + ".com";

    [Fact]
    public void Validate_254_karakter_eposta_gecerli() =>
        Assert.Null(ReservationRules.Validate(Req(email: Email(185)), Today));

    [Fact]
    public void Validate_255_karakter_eposta_reddedilir() =>
        Assert.Equal("Geçerli bir e-posta adresi girin.", ReservationRules.Validate(Req(email: Email(186)), Today));

    // Eşleşmeyen uzun girdi: eski kalıpta nokta iki gruba da girebildiği için süre uzunluğun karesiyle büyüyordu.
    [Fact]
    public void Validate_uzun_kotu_eposta_hizli_reddedilir()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = ReservationRules.Validate(Req(email: "a@" + new string('.', 50_000) + "@"), Today);
        sw.Stop();
        Assert.Equal("Geçerli bir e-posta adresi girin.", r);
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms sürdü");
    }

    // Kalıbın kendisi doğrusal mı: uzunluk sınırını atlayıp regex'i doğrudan uzun kötü girdiyle çağırır.
    // (Validate testi 254 sınırında durur; kalıp eski karesel haline dönse bile yeşil kalırdı.)
    [Fact]
    public void EmailRegex_uzun_kotu_girdide_dogrusal()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.DoesNotMatch(ReservationRules.EmailRegex(), "a@" + new string('.', 50_000) + "@");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 1000, $"{sw.ElapsedMilliseconds} ms sürdü");
    }

    [Fact]
    public void EmailRegex_sondaki_satir_sonunu_kabul_etmez() => Assert.DoesNotMatch(ReservationRules.EmailRegex(), "a@b.com\n");

    // Catch yolunu gerçek kalıbı bozmadan denemek için bilerek timeout'a düşen bir regex: (a+)+ iç içe tekrar.
    [Fact]
    public void SafeIsMatch_timeout_false_doner_istisna_sizmaz()
    {
        var yavas = new System.Text.RegularExpressions.Regex("^(a+)+$",
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var girdi = new string('a', 50) + "!";
        // Önce regex'in gerçekten timeout'a düştüğünü kanıtla (yoksa aşağıdaki kontrol catch yolunu denemiş olmaz)
        Assert.Throws<System.Text.RegularExpressions.RegexMatchTimeoutException>(() => yavas.IsMatch(girdi));
        Assert.False(ReservationRules.SafeIsMatch(yavas, girdi));
    }

    [Fact]
    public void Validate_bosluklu_buyuk_harfli_eposta_gecerli() =>
        Assert.Null(ReservationRules.Validate(Req(email: "  Ayse@Example.COM "), Today));

    [Theory]
    [InlineData(0)]   // çıkış = giriş (0 gece)
    [InlineData(-2)]  // çıkış girişten önce
    public void Validate_cikis_giristen_sonra_olmali(int nights) =>
        Assert.Equal("Çıkış tarihi giriş tarihinden sonra olmalıdır.",
            ReservationRules.Validate(Req(ci: Today.AddDays(5), co: Today.AddDays(5 + nights)), Today));

    [Fact]
    public void Validate_gecmis_giris() =>
        Assert.Equal("Giriş tarihi bugünden önce olamaz.",
            ReservationRules.Validate(Req(ci: Today.AddDays(-1), co: Today.AddDays(2)), Today));

    [Fact]
    public void Validate_ilk_hatayi_doner()
    {
        // Ad da e-posta da bozuk: sıra gereği ad hatası döner (frontend alan eşlemesi bu sıraya dayanır)
        Assert.Equal("Misafir adı boş olamaz.", ReservationRules.Validate(Req(name: "", email: "x"), Today));
    }

    [Theory]
    [InlineData("  Ali@X.COM ", "ali@x.com")]
    [InlineData(null, "")]
    public void NormalizeEmail_trim_ve_kucuk_harf(string? input, string expected) =>
        Assert.Equal(expected, ReservationRules.NormalizeEmail(input));

    static Room Room(decimal price) =>
        new() { Id = 2, HotelId = 1, Name = "Deniz Manzaralı Oda", PricePerNight = price, Hotel = new Hotel { Id = 1, Name = "Boğaz Palas Otel" } };

    [Fact]
    public void ToMailRequest_gece_ve_tutar()
    {
        var res = new Reservation { Id = 42, RoomId = 2, GuestName = "Ayşe", Email = "ayse@example.com",
            CheckIn = new(2027, 3, 1), CheckOut = new(2027, 3, 4) };

        var m = ReservationRules.ToMailRequest(res, Room(2500m));

        Assert.Equal(3, m.Nights);
        Assert.Equal(7500m, m.TotalPrice);
        Assert.Equal(42, m.ReservationId);
        Assert.Equal("Boğaz Palas Otel", m.HotelName);
        Assert.Equal("Deniz Manzaralı Oda", m.RoomName);
        Assert.Equal("ayse@example.com", m.Email);
    }

    [Theory]
    [InlineData(2026, 12, 31, 2027, 1, 2, 2)]   // yıl sonu geçişi
    [InlineData(2028, 2, 28, 2028, 3, 1, 2)]    // artık yıl: 29 Şubat sayılır
    public void ToMailRequest_ay_ve_yil_sonu(int y1, int m1, int d1, int y2, int m2, int d2, int nights)
    {
        var res = new Reservation { CheckIn = new(y1, m1, d1), CheckOut = new(y2, m2, d2) };
        var m = ReservationRules.ToMailRequest(res, Room(1999.99m));
        Assert.Equal(nights, m.Nights);
        Assert.Equal(nights * 1999.99m, m.TotalPrice);
    }
}
