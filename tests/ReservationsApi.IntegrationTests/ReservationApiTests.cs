using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ReservationsApi.Data;
using ReservationsApi.Models;

namespace ReservationsApi.IntegrationTests;

// HTTP → endpoint → EF Core → gerçek Postgres. xUnit her test için yeni sınıf örneği yaratır; fixture ortaktır.
// Tüm DB testleri "db" collection'ında: aynı collection seri çalışır, testler birbirinin verisini görmez.
[Collection("db")]
public sealed class ReservationApiTests(ApiFixture fx) : IAsyncLifetime
{
    readonly HttpClient _http = fx.Client;
    // Test iptal edilince (timeout, Ctrl+C) HTTP istekleri de iptal olsun (xUnit1051).
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await fx.ResetAsync();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    // "Bugün"den uzak gelecek tarihler: giriş < bugün doğrulamasına takılmaz, saat dilimi sınırından etkilenmez.
    static DateOnly Day(int n) => DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30 + n);

    static string Q(DateOnly ci, DateOnly co) => $"checkIn={ci:yyyy-MM-dd}&checkOut={co:yyyy-MM-dd}";

    Task<HttpResponseMessage> Book(int roomId, DateOnly ci, DateOnly co, string name = "Test Misafir",
        string email = "misafir@example.com") =>
        _http.PostAsJsonAsync("/api/reservations", new CreateReservationRequest(roomId, name, email, ci, co), Ct);

    static async Task<string?> Detail(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<ProblemDetails>(Ct))?.Detail;

    // --- Arama (IsFree regresyonu: eski kodda tarihli arama 500 veriyordu) ---

    [Fact]
    public async Task Tarihli_otel_aramasi_200()
    {
        var r = await _http.GetAsync($"/api/hotels?{Q(Day(0), Day(3))}", Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(3, (await r.Content.ReadFromJsonAsync<List<HotelDto>>(Ct))!.Count);
    }

    [Fact]
    public async Task Tarihli_oda_aramasi_200()
    {
        var r = await _http.GetAsync($"/api/hotels/1/rooms?{Q(Day(0), Day(3))}", Ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal([1, 2, 3, 4], (await r.Content.ReadFromJsonAsync<List<RoomDto>>(Ct))!.Select(x => x.Id));
    }

    [Fact]
    public async Task Dolu_oda_aramadan_duser()
    {
        Assert.Equal(HttpStatusCode.Created, (await Book(1, Day(0), Day(3))).StatusCode);

        var rooms = await _http.GetFromJsonAsync<List<RoomDto>>($"/api/hotels/1/rooms?{Q(Day(1), Day(2))}", Ct);
        Assert.Equal([2, 3, 4], rooms!.Select(x => x.Id));
        // Çakışmayan tarih: oda yine listede
        rooms = await _http.GetFromJsonAsync<List<RoomDto>>($"/api/hotels/1/rooms?{Q(Day(3), Day(5))}", Ct);
        Assert.Contains(rooms!, x => x.Id == 1);
    }

    [Fact]
    public async Task Tum_odalari_dolu_otel_listeden_duser()
    {
        foreach (var room in new[] { 8, 9, 10 })   // İzmir: Ege Körfez Butik Otel'in tüm odaları
            Assert.Equal(HttpStatusCode.Created, (await Book(room, Day(0), Day(2))).StatusCode);

        var hotels = await _http.GetFromJsonAsync<List<HotelDto>>($"/api/hotels?{Q(Day(0), Day(2))}", Ct);
        Assert.Equal(2, hotels!.Count);
        Assert.DoesNotContain(hotels, h => h.Id == 3);
    }

    // --- Çakışma: Postgres EXCLUDE kısıtı (InMemory'de bu kısıt yok) ---

    [Fact]
    public async Task Ayni_oda_cakisan_tarih_409()
    {
        Assert.Equal(HttpStatusCode.Created, (await Book(2, Day(0), Day(4))).StatusCode);
        var r = await Book(2, Day(2), Day(6), email: "baska@example.com");
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("Bu oda seçilen tarihlerde zaten rezerve edilmiş.", await Detail(r));
        // 201'in INSERT'i + 409'un TEK INSERT'i. 23P01 tekrar denenseydi 4 olurdu (maxRetryCount 2).
        Assert.Equal(2, fx.Inserts.Count);
    }

    [Fact]
    public void Retry_stratejisi_acik()
    {
        // Yukarıdaki "tek deneme" testi anlamlı olsun: strateji gerçekten retry yapan strateji mi?
        using var scope = fx.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Fact]
    public async Task Cikis_gunu_yeni_giris_olabilir_201()
    {
        // Yarı açık aralık [giriş, çıkış): Day(3) sabahı biri çıkar, aynı gün öbürü girer
        Assert.Equal(HttpStatusCode.Created, (await Book(2, Day(0), Day(3))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Book(2, Day(3), Day(5))).StatusCode);
    }

    [Fact]
    public async Task Iptal_tarihi_serbest_birakir()
    {
        var first = await (await Book(3, Day(0), Day(2))).Content.ReadFromJsonAsync<ReservationDto>(Ct);

        var cancel = await _http.PostAsync($"/api/reservations/{first!.Id}/cancel", null, Ct);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        Assert.Equal("Cancelled", (await cancel.Content.ReadFromJsonAsync<ReservationDto>(Ct))!.Status);

        Assert.Equal(HttpStatusCode.Created, (await Book(3, Day(0), Day(2))).StatusCode);
        // İptal tekrar çağrılırsa da 200 (idempotent)
        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync($"/api/reservations/{first.Id}/cancel", null, Ct)).StatusCode);
    }

    // --- Doğrulama ve 404 ---

    public static TheoryData<string, string, int, int, string> Invalid => new()
    {
        { "", "misafir@example.com", 0, 2, "Misafir adı boş olamaz." },
        { "Test", "bozuk-eposta", 0, 2, "Geçerli bir e-posta adresi girin." },
        { "Test", "misafir@example.com", 2, 2, "Çıkış tarihi giriş tarihinden sonra olmalıdır." },
        { "Test", "misafir@example.com", -40, -38, "Giriş tarihi bugünden önce olamaz." },
    };

    [Theory, MemberData(nameof(Invalid))]
    public async Task Gecersiz_istek_400(string name, string email, int ci, int co, string detail)
    {
        var r = await Book(1, Day(ci), Day(co), name, email);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(detail, await Detail(r));
        Assert.Empty(fx.Mail.Bodies);   // geçersiz istek maile ulaşmaz
    }

    [Fact]
    public async Task Aramada_tek_tarih_400()
    {
        var r = await _http.GetAsync($"/api/hotels?checkIn={Day(0):yyyy-MM-dd}", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("checkIn ve checkOut birlikte verilmelidir.", await Detail(r));
    }

    [Fact]
    public async Task Olmayan_oda_404()
    {
        var r = await Book(999, Day(0), Day(2));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("Oda bulunamadı.", await Detail(r));
    }

    [Fact]
    public async Task Location_basligi_ve_GET_id()
    {
        var created = await Book(4, Day(0), Day(2), email: "  Misafir@Example.COM ");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await created.Content.ReadFromJsonAsync<ReservationDto>(Ct);
        Assert.Equal($"/api/reservations/{body!.Id}", created.Headers.Location!.OriginalString);

        var got = await _http.GetFromJsonAsync<ReservationDto>(created.Headers.Location, Ct);
        // Postgres timestamp mikrosaniye saklar, .NET 100 ns: POST yanıtındaki CreatedAt GET'tekinden <1 µs farklı olabilir
        Assert.Equal(body with { CreatedAt = got!.CreatedAt }, got);
        Assert.True((body.CreatedAt - got.CreatedAt).Duration() < TimeSpan.FromMicroseconds(1));
        Assert.Equal("misafir@example.com", got.Email);   // normalize edilerek kaydedildi

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/reservations/99999", Ct)).StatusCode);
    }

    // --- Mail: yumuşak bağımlılık ---

    [Fact]
    public async Task Mail_istegi_gece_ve_tutar_dogru()
    {
        Assert.Equal(HttpStatusCode.Created, (await Book(2, Day(0), Day(3))).StatusCode);   // 3 gece × 3500

        var mail = JsonDocument.Parse(Assert.Single(fx.Mail.Bodies)).RootElement;
        Assert.Equal(3, mail.GetProperty("nights").GetInt32());
        Assert.Equal(10500m, mail.GetProperty("totalPrice").GetDecimal());
        Assert.Equal("Boğaz Palas Otel", mail.GetProperty("hotelName").GetString());
        Assert.Equal("Deniz Manzaralı Oda", mail.GetProperty("roomName").GetString());
    }

    [Fact]
    public async Task Mail_servisi_hata_verse_de_201()
    {
        fx.Mail.Behavior = FakeMailHandler.Mode.Error;
        Assert.Equal(HttpStatusCode.Created, (await Book(1, Day(0), Day(2))).StatusCode);
        Assert.Single(fx.Mail.Bodies);   // mail denendi, 500 aldı, rezervasyon yine de oluştu
    }

    [Fact]
    public async Task Mail_servisi_yanit_vermese_de_201()
    {
        fx.Mail.Behavior = FakeMailHandler.Mode.Hang;
        var sw = Stopwatch.StartNew();

        var r = await Book(1, Day(0), Day(2));

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.True(fx.Mail.HangCancelled, "Timeout sahte handler'ın token'ını iptal etmeliydi");
        Assert.InRange(sw.Elapsed.TotalSeconds, 2.5, 10);   // Program.cs: HttpClient.Timeout = 3 sn
    }
}
