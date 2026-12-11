using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ReservationsApi.Data;
using ReservationsApi.Endpoints;
using ReservationsApi.Mail;

// Kubernetes'teki migration Job'u: "dotnet ReservationsApi.dll --migrate-only" → şemayı güncelle ve çık (HTTP açılmaz).
// Tam olarak "--migrate-only", tek başına: "--migrate-only=true" yakalanmaz (uygulama normal açılır, Job bitmez);
// arkasından başka "--anahtar değer" gelirse komut satırı config'i onu bu anahtarın değeri sanar.
var migrateOnly = args.Contains("--migrate-only");

var builder = WebApplication.CreateBuilder(args);

// Connection string sadece ortam değişkeninden gelir: ConnectionStrings__Default
var cs = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(cs))
    throw new InvalidOperationException("ConnectionStrings__Default ortam değişkeni tanımlı değil.");

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs, npgsql =>
        // Geçici hatalarda (kopmuş bağlantı 57P01, bağlantı reddi...) en fazla 2 kez daha dene, beklemeler ≤ 2 sn.
        // 23P01 (çakışan rezervasyon) geçici sayılmaz, tekrar denenmez → tek denemede 409 (integration testi).
        // DİKKAT: elle BeginTransaction eklenirse db.Database.CreateExecutionStrategy().ExecuteAsync(...) ile sarılmalı.
        npgsql.EnableRetryOnFailure(maxRetryCount: 2, maxRetryDelay: TimeSpan.FromSeconds(2), errorCodesToAdd: null))
    // 409 (23P01) beklenen iş kuralı: EF bunu Error + stack trace loglamasın (Aşama 6 alarmlarını kirletir).
    // Kayıt kaybolmaz, Information'a iner; yakalanmayan hatalar ASP.NET tarafında yine Error loglanır.
    .ConfigureWarnings(w => w.Log(
        (RelationalEventId.CommandError, LogLevel.Information),
        (CoreEventId.SaveChangesFailed, LogLevel.Information))));
// Mail servisi adresi sadece ortam değişkeninden: MailService__BaseUrl
var mailUrl = builder.Configuration["MailService:BaseUrl"];
// Yapılandırma hatası → fail-fast (açılışta patla). Bozuk adres ilk rezervasyonda 500 üretmesin.
if (!Uri.TryCreate(mailUrl, UriKind.Absolute, out var mailUri))
    throw new InvalidOperationException("MailService__BaseUrl tanımlı değil veya geçerli bir mutlak URL değil (örn. http://mail-service-api:8080).");
builder.Services.AddHttpClient<MailServiceClient>(c =>
{
    c.BaseAddress = mailUri;
    c.Timeout = TimeSpan.FromSeconds(3);   // mail yavaşsa rezervasyon yanıtı en fazla 3 sn gecikir
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// using: --migrate-only ile erken çıkışta da dispose edilir, console logger kuyruğu boşalır (son migration logları kaybolmasın)
using var app = builder.Build();

// compose ve testler: açılışta migrate (varsayılan). Kubernetes: Database__MigrateOnStartup=false, migration'ı Job yapar.
if (migrateOnly || app.Configuration.GetValue("Database:MigrateOnStartup", true))
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}
if (migrateOnly) return;   // hata olursa Migrate fırlatır → çıkış kodu ≠ 0 → Job yeniden dener

// Swagger sadece Development'ta: /swagger
if (app.Environment.IsDevelopment()){
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapApi();
app.Run();
