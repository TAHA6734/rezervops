using System.Text.RegularExpressions;

namespace MailServiceApi.Mail;

public partial record ReservationMailRequest(
    int ReservationId, string GuestName, string Email, string HotelName, string RoomName,
    DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalPrice)
{
    // reservations-api ReservationRules ile aynı kalıp: domain parçalarında nokta yok (doğrusal süre),
    // \z: $ gibi sondaki satır sonunu kabul etmez (burada Trim yok), timeout ikinci emniyet.
    [GeneratedRegex(@"^[^@\s]+@[^@\s.]+(?:\.[^@\s.]+)+\z", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    internal static partial Regex EmailRegex();

    const int MaxEmailLength = 254; // RFC 5321 yol sınırı

    // Fail closed: zaman aşımına düşen girdi "geçersiz" sayılır (400), istisna 500'e dönüşmez.
    internal static bool SafeIsMatch(Regex re, string input)
    {
        try { return re.IsMatch(input); }
        catch (RegexMatchTimeoutException) { return false; }
    }

    // Boşsa hata sözlüğü boş döner; ValidationProblem 400 ProblemDetails üretir.
    public Dictionary<string, string[]> Validate()
    {
        var e = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(GuestName)) e[nameof(GuestName)] = ["Misafir adı boş olamaz."];
        if (string.IsNullOrWhiteSpace(HotelName)) e[nameof(HotelName)] = ["Otel adı boş olamaz."];
        if (string.IsNullOrWhiteSpace(RoomName)) e[nameof(RoomName)] = ["Oda adı boş olamaz."];
        var email = Email ?? "";
        if (email.Length > MaxEmailLength || !SafeIsMatch(EmailRegex(), email))
            e[nameof(Email)] = ["Geçerli bir e-posta adresi girin."];
        if (CheckOut <= CheckIn) e[nameof(CheckOut)] = ["Çıkış tarihi giriş tarihinden sonra olmalı."];
        if (Nights <= 0) e[nameof(Nights)] = ["Gece sayısı 0'dan büyük olmalı."];
        if (TotalPrice < 0) e[nameof(TotalPrice)] = ["Toplam tutar negatif olamaz."];
        return e;
    }
}
