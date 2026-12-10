using System.Text.RegularExpressions;
using ReservationsApi.Mail;
using ReservationsApi.Models;

namespace ReservationsApi.Endpoints;

// POST /api/reservations'ın saf (DB/HTTP'siz) kuralları: unit test edilebilsin diye endpoint'ten ayrı.
public static partial class ReservationRules
{
    // Domain parçalarında nokta yok: kalıp belirsiz değil, süre doğrusal.
    // \z: $ gibi sondaki satır sonunu kabul etmez. Timeout ikinci emniyet.
    [GeneratedRegex(@"^[^@\s]+@[^@\s.]+(?:\.[^@\s.]+)+\z", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    internal static partial Regex EmailRegex();

    const int MaxEmailLength = 254; // RFC 5321 yol sınırı

    public static string NormalizeEmail(string? email) => (email ?? "").Trim().ToLowerInvariant();

    static bool IsValidEmail(string email) => email.Length <= MaxEmailLength && SafeIsMatch(EmailRegex(), email);

    // Fail closed: zaman aşımına düşen girdi "geçersiz" sayılır (400), istisna 500'e dönüşmez.
    internal static bool SafeIsMatch(Regex re, string input)
    {
        try { return re.IsMatch(input); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    // İlk hatanın metni (400 detail) ya da null. Sıra önemli: frontend metni alana eşler.
    public static string? Validate(CreateReservationRequest req, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(req.GuestName)) return "Misafir adı boş olamaz.";
        if (!IsValidEmail(NormalizeEmail(req.Email))) return "Geçerli bir e-posta adresi girin.";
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
