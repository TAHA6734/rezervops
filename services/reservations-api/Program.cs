using Microsoft.EntityFrameworkCore;
using ReservationsApi.Data;
using ReservationsApi.Endpoints;

var builder = WebApplication.CreateBuilder(args);

// Connection string sadece ortam değişkeninden gelir: ConnectionStrings__Default
var cs = builder.Configuration.GetConnectionString("Default");
if (string.IsNullOrWhiteSpace(cs))
    throw new InvalidOperationException("ConnectionStrings__Default ortam değişkeni tanımlı değil.");

builder.Services.AddDbContext<AppDbContext>(o => o.UseNpgsql(cs));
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
