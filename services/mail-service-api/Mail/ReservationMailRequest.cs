namespace MailServiceApi.Mail;

public record ReservationMailRequest(
    int ReservationId, string GuestName, string Email, string HotelName, string RoomName,
    DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalPrice)
{
    // Boşsa hata sözlüğü boş döner; ValidationProblem 400 ProblemDetails üretir.
    public Dictionary<string, string[]> Validate()
    {
        var e = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(GuestName)) e[nameof(GuestName)] = ["Misafir adı boş olamaz."];
        if (string.IsNullOrWhiteSpace(HotelName)) e[nameof(HotelName)] = ["Otel adı boş olamaz."];
        if (string.IsNullOrWhiteSpace(RoomName)) e[nameof(RoomName)] = ["Oda adı boş olamaz."];
        if (!System.Text.RegularExpressions.Regex.IsMatch(Email ?? "", @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            e[nameof(Email)] = ["Geçerli bir e-posta adresi girin."];
        if (CheckOut <= CheckIn) e[nameof(CheckOut)] = ["Çıkış tarihi giriş tarihinden sonra olmalı."];
        if (Nights <= 0) e[nameof(Nights)] = ["Gece sayısı 0'dan büyük olmalı."];
        if (TotalPrice < 0) e[nameof(TotalPrice)] = ["Toplam tutar negatif olamaz."];
        return e;
    }
}
