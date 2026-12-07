using System.Text.RegularExpressions;
using ReservationsApi.Mail;
using ReservationsApi.Models;

namespace ReservationsApi.Endpoints;

// POST /api/reservations'ın saf (DB/HTTP'siz) kuralları: unit test edilebilsin diye endpoint'ten ayrı.
public static partial class ReservationRules
{
    [GeneratedRegex(@"^[^@\s]+@[^@\s]+\.[^@\s]+$")]
    private static partial Regex EmailRegex();

    public static string NormalizeEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    // İlk hatanın metni (400 detail) ya da null. Sıra önemli: frontend metni alana eşler.
    public static string? Validate(CreateReservationRequest req, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(req.GuestName)) return "Misafir adı boş olamaz.";
        if (!EmailRegex().IsMatch(NormalizeEmail(req.Email))) return "Geçerli bir e-posta adresi girin.";
        if (req.CheckOut <= req.CheckIn) return "Çıkış tarihi giriş tarihinden sonra olmalıdır.";
        if (req.CheckIn < today) return "Giriş tarihi bugünden önce olamaz.";
        return null;
    }

    public static ReservationMailRequest ToMailRequest(Reservation res, Room room)
    {
        var nights = res.CheckOut.DayNumber - res.CheckIn.DayNumber;
        return new(res.Id, res.GuestName, res.Email, room.Hotel!.Name, room.Name,
            res.CheckIn, res.CheckOut, nights, nights * room.PricePerNight);
    }
}
