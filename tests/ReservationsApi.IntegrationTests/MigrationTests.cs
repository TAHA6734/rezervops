using System.Diagnostics;
using Npgsql;

namespace ReservationsApi.IntegrationTests;

// Kubernetes'teki migration Job'unun iki yarısı: Job "--migrate-only" ile şemayı kurar, API pod'ları
// Database__MigrateOnStartup=false ile şemaya dokunmaz. Her test aynı container'da kendi boş veritabanını kullanır.
[Collection("db")]
public class MigrationTests(ApiFixture fx)
{
    static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MigrateOnly_semayi_kurar_ve_cikar()
    {
        var cs = await FreshDatabaseAsync();

        // Job'daki gibi: aynı uygulama, ayrı süreç, sadece argüman farklı
        var psi = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "ReservationsApi.dll"), "--migrate-only"])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.Environment["ConnectionStrings__Default"] = cs;
        psi.Environment["MailService__BaseUrl"] = "http://mail.test";
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEndAsync(Ct);
        var stderr = p.StandardError.ReadToEndAsync(Ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            await p.WaitForExitAsync(timeout.Token);   // HTTP açılsaydı süreç bitmez, burada zaman aşımı olurdu
        }
        catch (OperationCanceledException)
        {
            p.Kill(entireProcessTree: true);           // arkada port dinleyen sahipsiz süreç kalmasın
            Assert.Fail($"--migrate-only 60 sn'de bitmedi\n{await stdout}\n{await stderr}");
        }

        Assert.True(p.ExitCode == 0, $"çıkış kodu {p.ExitCode}\n{await stdout}\n{await stderr}");
        Assert.True(await TableExistsAsync(cs, "reservations"));
    }

    [Fact]
    public async Task MigrateOnStartup_false_semaya_dokunmaz()
    {
        var cs = await FreshDatabaseAsync();
        using var factory = new ApiFactory(cs, "http://mail.test", new FakeMailHandler(), migrateOnStartup: false);
        using var client = factory.CreateClient();   // uygulama açıldı

        Assert.False(await TableExistsAsync(cs, "reservations"));
    }

    async Task<string> FreshDatabaseAsync()
    {
        var name = "mig_" + Guid.NewGuid().ToString("N");
        await using (var conn = new NpgsqlConnection(fx.ConnectionString))
        {
            await conn.OpenAsync(Ct);
            await using var cmd = new NpgsqlCommand($"CREATE DATABASE {name}", conn);
            await cmd.ExecuteNonQueryAsync(Ct);
        }
        return new NpgsqlConnectionStringBuilder(fx.ConnectionString) { Database = name }.ConnectionString;
    }

    static async Task<bool> TableExistsAsync(string cs, string table)
    {
        await using var conn = new NpgsqlConnection(cs);
        await conn.OpenAsync(Ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @t", conn);
        cmd.Parameters.AddWithValue("t", table);
        return (long)(await cmd.ExecuteScalarAsync(Ct))! == 1;
    }
}
