using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using ReservationsApi.Data;
using ReservationsApi.Endpoints;
using ReservationsApi.Mail;

var builder = WebApplication.CreateBuilder(args);

// Connection string sadece ortam değişkeninden gelir: ConnectionStrings__Default
var cs = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(cs))
    throw new InvalidOperationException("ConnectionStrings__Default ortam değişkeni tanımlı değil.");

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs)
    // 409 (23P01) beklenen iş kuralı: EF bunu Error + stack trace loglamasın (Aşama 6 alarmlarını kirletir).
    // Kayıt kaybolmaz, Information'a iner; yakalanmayan hatalar ASP.NET tarafında yine Error loglanır.
    .ConfigureWarnings(w => w.Log(
        (RelationalEventId.CommandError, LogLevel.Information),
        (CoreEventId.SaveChangesFailed, LogLevel.Information))));
// Mail servisi adresi sadece ortam değişkeninden: MailService__BaseUrl
var mailUrl = builder.Configuration["MailService:BaseUrl"];
if (string.IsNullOrWhiteSpace(mailUrl))
    throw new InvalidOperationException("MailService__BaseUrl ortam değişkeni tanımlı değil.");
builder.Services.AddHttpClient<MailServiceClient>(c =>
{
    c.BaseAddress = new Uri(mailUrl);
    c.Timeout = TimeSpan.FromSeconds(3);   // mail yavaşsa rezervasyon yanıtı en fazla 3 sn gecikir
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// shortcut: açılışta migrate, prod'da ayrı job aşama 4'te
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();

// Swagger sadece Development'ta: /swagger
if (app.Environment.IsDevelopment()){
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapApi();
app.Run();
