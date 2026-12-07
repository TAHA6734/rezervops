using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ReservationsApi.Mail;
using ReservationsApi.IntegrationTests;
using Testcontainers.PostgreSql;

// Container + uygulama tüm test çalıştırması için 1 kez kurulur (assembly fixture).
[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace ReservationsApi.IntegrationTests;

// Gerçek Postgres (compose ile aynı imaj) + gerçek uygulama (Program.cs, migration'lar dahil).
public sealed class ApiFixture : IAsyncLifetime
{
    readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public FakeMailHandler Mail { get; } = new();
    public ApiFactory Factory { get; private set; } = null!;
    public HttpClient Client { get; private set; } = null!;
    public string ConnectionString => _db.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _db.StartAsync();                       // docker run postgres:17-alpine (rastgele boş port)
        Factory = new ApiFactory(ConnectionString, "http://mail.test", Mail);
        Client = Factory.CreateClient();              // uygulama açılır, Migrate() şemayı kurar
    }

    // Her testten önce: rezervasyonlar silinir, ID'ler 1'den başlar. Otel/oda seed'i migration'dan gelir, kalır.
    public async Task ResetAsync()
    {
        Mail.Reset();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("TRUNCATE reservations RESTART IDENTITY", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Client?.Dispose();
        if (Factory is not null) await Factory.DisposeAsync();
        await _db.DisposeAsync();                     // container durdurulur ve silinir
    }
}

public sealed class ApiFactory(string connectionString, string mailBaseUrl, HttpMessageHandler mail)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // UseSetting, Program.cs'in builder.Configuration'dan erken okuduğu değerlere de ulaşır (ortam değişkeni gibi).
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("MailService:BaseUrl", mailBaseUrl);
        // Gerçek mail-service-api yerine sahte handler: ağ yok, davranışı test belirler.
        builder.ConfigureTestServices(s =>
            s.AddHttpClient<MailServiceClient>().ConfigurePrimaryHttpMessageHandler(() => mail));
    }
}

public sealed class FakeMailHandler : HttpMessageHandler
{
    public enum Mode { Ok, Error, Hang }

    public Mode Behavior { get; set; } = Mode.Ok;
    public List<string> Bodies { get; } = [];
    public bool HangCancelled { get; private set; }

    public void Reset() { Behavior = Mode.Ok; Bodies.Clear(); HangCancelled = false; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Bodies.Add(await request.Content!.ReadAsStringAsync(ct));
        if (Behavior == Mode.Hang)
        {
            // Token'a uyar: HttpClient 3 sn timeout'ta iptal eder, bu görev biter (asılı görev kalmaz).
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { HangCancelled = true; throw; }
        }
        return new HttpResponseMessage(Behavior == Mode.Error ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
    }
}
