using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReservationsApi.Data;
using ReservationsApi.Mail;
using ReservationsApi.Models;

namespace ReservationsApi.Endpoints;

public static partial class ApiEndpoints
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    public static void MapApi(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Text("Healthy")).WithSummary("Sağlık kontrolü");

        app.MapGet("/api/cities", (AppDbContext db) =>
            db.Hotels.Select(h => h.City).Distinct().OrderBy(c => c).ToListAsync())
            .WithSummary("Şehir listesi (tekil, sıralı)");

        app.MapGet("/api/hotels", async (AppDbContext db, string? city, DateOnly? checkIn, DateOnly? checkOut) =>
        {
            if (DateError(checkIn, checkOut) is { } err) return err;
            var q = db.Hotels.AsQueryable();
            // Birebir eşleşme: ToLower/ILIKE yok (Türkçe İ/ı sorunu)
            if (!string.IsNullOrEmpty(city)) q = q.Where(h => h.City == city);
            if (checkIn is { } ci && checkOut is { } co)
                // Koşul satır içi olmalı: EF, C# metodu çağrısını (eski IsFree) SQL'e çeviremez → 500
                // Yarı açık aralık [giriş, çıkış): çıkış günü başka misafirin giriş günü olabilir
                q = q.Where(h => db.Rooms.Any(r => r.HotelId == h.Id &&
                    !db.Reservations.Any(x => x.RoomId == r.Id && x.Status == "Active" && x.CheckIn < co && ci < x.CheckOut)));
            return Results.Ok(await q.OrderBy(h => h.Name)
                .Select(h => new HotelDto(h.Id, h.Name, h.City, h.Description)).ToListAsync());
        }).WithSummary("Otelleri listele; şehir birebir eşleşir, tarih verilirse boş odası olanlar döner")
        .Produces<List<HotelDto>>().ProducesProblem(400);

        app.MapGet("/api/hotels/{id:int}/rooms", async (AppDbContext db, int id, DateOnly? checkIn, DateOnly? checkOut) =>
        {
            if (DateError(checkIn, checkOut) is { } err) return err;
            var q = db.Rooms.Where(r => r.HotelId == id);
            if (checkIn is { } ci && checkOut is { } co)
                q = q.Where(r => !db.Reservations.Any(x => x.RoomId == r.Id && x.Status == "Active" && x.CheckIn < co && ci < x.CheckOut));
            return Results.Ok(await q.OrderBy(r => r.Id).Select(ToRoomDto).ToListAsync());
        }).WithSummary("Otelin odaları; tarih verilirse sadece boş olanlar")
        .Produces<List<RoomDto>>().ProducesProblem(400);

        app.MapGet("/api/rooms/{id:int}", async (AppDbContext db, int id) =>
            await db.Rooms.Where(r => r.Id == id).Select(ToRoomDto).FirstOrDefaultAsync() is { } room
                ? Results.Ok(room) : Problem(404, "Oda bulunamadı."))
            .WithSummary("Oda detayı (otel bilgisiyle)")
            .Produces<RoomDto>().ProducesProblem(404);

        app.MapPost("/api/reservations", async (AppDbContext db, MailServiceClient mail, CreateReservationRequest req) =>
        {
            // shortcut: Türkiye saati sabit UTC+3 varsayıldı, çok bölgeli kullanımda saat dilimi ayarı gerekir
            var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
            var email = (req.Email ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(req.GuestName)) return Problem(400, "Misafir adı boş olamaz.");
            if (!EmailRegex().IsMatch(email)) return Problem(400, "Geçerli bir e-posta adresi girin.");
            if (req.CheckOut <= req.CheckIn) return Problem(400, "Çıkış tarihi giriş tarihinden sonra olmalıdır.");
            if (req.CheckIn < today) return Problem(400, "Giriş tarihi bugünden önce olamaz.");
            var room = await db.Rooms.Include(r => r.Hotel).FirstOrDefaultAsync(r => r.Id == req.RoomId);
            if (room is null) return Problem(404, "Oda bulunamadı.");

            var res = new Reservation
            {
                RoomId = req.RoomId, GuestName = req.GuestName.Trim(), Email = email,
                CheckIn = req.CheckIn, CheckOut = req.CheckOut, Status = "Active", CreatedAt = DateTime.UtcNow
            };
            db.Reservations.Add(res);
            try { await db.SaveChangesAsync(); }
            // 23P01 = exclusion_violation: no_overlapping_reservations kısıtı ihlal edildi
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: "23P01" })
            {
                return Problem(409, "Bu oda seçilen tarihlerde zaten rezerve edilmiş.");
            }
            // Kayıt başarılı: şimdi mail. Hata olsa da (servis kapalı/yavaş) rezervasyon geçerli, yine 201.
            var nights = res.CheckOut.DayNumber - res.CheckIn.DayNumber;
            await mail.SendConfirmationAsync(new ReservationMailRequest(
                res.Id, res.GuestName, res.Email, room.Hotel!.Name, room.Name,
                res.CheckIn, res.CheckOut, nights, nights * room.PricePerNight));
            return Results.Created($"/api/reservations/{res.Id}", ReservationDto.From(res));
        }).WithSummary("Rezervasyon oluştur; çakışma varsa 409")
        .Produces<ReservationDto>(201).ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);

        app.MapGet("/api/reservations/{id:int}", async (AppDbContext db, int id) =>
            await db.Reservations.FindAsync(id) is { } res
                ? Results.Ok(ReservationDto.From(res)) : Problem(404, "Rezervasyon bulunamadı."))
            .WithSummary("Rezervasyon detayı (POST /api/reservations Location başlığının hedefi)")
            .Produces<ReservationDto>().ProducesProblem(404);

        app.MapPost("/api/reservations/{id:int}/cancel", async (AppDbContext db, int id) =>
        {
            var res = await db.Reservations.FindAsync(id);
            if (res is null) return Problem(404, "Rezervasyon bulunamadı.");
            if (res.Status != "Cancelled") { res.Status = "Cancelled"; await db.SaveChangesAsync(); }
            return Results.Ok(ReservationDto.From(res));
        }).WithSummary("Rezervasyonu iptal et (tekrar çağrılırsa da 200)")
        .Produces<ReservationDto>().ProducesProblem(404);

        // shortcut: kimlik doğrulama yok; e-postayı bilen listeyi görür, ID'yi bilen iptal eder (ID'ler ardışık). Aşama 7'den önce Guid iptal token'ı + kimlik doğrulama gerekir
        app.MapGet("/api/reservations", async (AppDbContext db, string? email) =>
        {
            if (string.IsNullOrWhiteSpace(email)) return Problem(400, "email parametresi zorunludur.");
            var e = email.Trim().ToLowerInvariant();
            return Results.Ok(await db.Reservations.Where(r => r.Email == e).OrderByDescending(r => r.CreatedAt)
                .Select(r => ReservationDto.From(r)).ToListAsync());
        }).WithSummary("E-postaya ait rezervasyonlar")
        .Produces<List<ReservationDto>>().ProducesProblem(400);
    }

    private static readonly System.Linq.Expressions.Expression<Func<Room, RoomDto>> ToRoomDto =
        r => new RoomDto(r.Id, r.HotelId, r.Hotel!.Name, r.Name, r.Capacity, r.PricePerNight);

    private static IResult? DateError(DateOnly? ci, DateOnly? co) =>
        (ci is null) != (co is null) ? Problem(400, "checkIn ve checkOut birlikte verilmelidir.")
        : ci is { } a && co is { } b && b <= a ? Problem(400, "Çıkış tarihi giriş tarihinden sonra olmalıdır.")
        : null;

    private static IResult Problem(int status, string detail) =>
        Results.Problem(new ProblemDetails { Status = status, Detail = detail });
}
