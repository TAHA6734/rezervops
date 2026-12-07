using MailServiceApi.Mail;

var builder = WebApplication.CreateBuilder(args);

// SMTP ayarları sadece config/ortam değişkeninden gelir: Smtp__Host, Smtp__Port, Smtp__From
var host = builder.Configuration["Smtp:Host"];
var port = builder.Configuration.GetValue<int?>("Smtp:Port");
var from = builder.Configuration["Smtp:From"];
if (string.IsNullOrWhiteSpace(host) || port is null || string.IsNullOrWhiteSpace(from))
    throw new InvalidOperationException("Smtp__Host, Smtp__Port ve Smtp__From ortam değişkenleri tanımlı olmalı.");

// Yapılandırma hatası → fail-fast: bozuk From her istekte 502 vermesin, açılışta patlasın.
if (!MimeKit.MailboxAddress.TryParse(from, out _))
    throw new InvalidOperationException("Smtp__From geçerli bir adres değil (örn. Rezervops <noreply@rezervops.local>).");
builder.Services.AddSingleton(new SmtpSettings(host, port.Value, from));
builder.Services.AddSingleton<MailSender>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// Swagger sadece Development'ta: /swagger
if (app.Environment.IsDevelopment()){
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapGet("/health", () => Results.Text("Healthy"));

app.MapPost("/api/mail/reservation-confirmation", async (
    ReservationMailRequest req, MailSender sender, ILogger<MailSender> log, CancellationToken ct) =>
{
    var errors = req.Validate();
    if (errors.Count > 0)
        return Results.ValidationProblem(errors, title: "Geçersiz istek");

    try
    {
        await sender.SendAsync(req, ct);
        return Results.Ok(new { gonderildi = true });
    }
    // İstemci vazgeçtiyse (reservations-api 3 sn timeout) bu bir mail hatası değil; Error loglama
    catch (Exception ex) when (!ct.IsCancellationRequested)
    {
        // Ayrıntı sadece logda; istemciye iç hata metni verilmez.
        log.LogError(ex, "Rezervasyon #{Id} maili gönderilemedi", req.ReservationId);
        return Results.Problem(title: "Mail gönderilemedi", statusCode: StatusCodes.Status502BadGateway);
    }
}).Produces(200).ProducesValidationProblem().ProducesProblem(502);

app.Run();
