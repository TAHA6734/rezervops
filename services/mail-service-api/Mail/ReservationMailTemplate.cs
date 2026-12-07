using System.Globalization;
using System.Net;

namespace MailServiceApi.Mail;

public static class ReservationMailTemplate
{
    static readonly CultureInfo Tr = new("tr-TR");

    public static (string Subject, string Html, string Text) Build(ReservationMailRequest r)
    {
        var checkIn = r.CheckIn.ToString("d MMMM yyyy", Tr);
        var checkOut = r.CheckOut.ToString("d MMMM yyyy", Tr);
        var price = r.TotalPrice.ToString("C2", Tr); // örn. ₺1.234,50

        var subject = $"Rezervasyon onayı #{r.ReservationId} - {r.HotelName}";

        // Kullanıcıdan gelen her alan HTML'e girmeden önce kodlanır.
        string H(string s) => WebUtility.HtmlEncode(s);
        string Row(string label, string value) =>
            $"<tr><td style=\"padding:8px;border-bottom:1px solid #e5e7eb;color:#6b7280\">{label}</td>" +
            $"<td style=\"padding:8px;border-bottom:1px solid #e5e7eb\"><b>{H(value)}</b></td></tr>";

        var html = $"""
            <div style="font-family:Arial,sans-serif;max-width:560px;margin:auto">
              <h2 style="color:#0f766e">Rezervasyonunuz onaylandı</h2>
              <p>Merhaba {H(r.GuestName)}, rezervasyonunuz alındı.</p>
              <table style="width:100%;border-collapse:collapse">
                {Row("Rezervasyon no", "#" + r.ReservationId)}
                {Row("Otel", r.HotelName)}
                {Row("Oda", r.RoomName)}
                {Row("Giriş", checkIn)}
                {Row("Çıkış", checkOut)}
                {Row("Gece sayısı", r.Nights.ToString(Tr))}
                {Row("Toplam tutar", price)}
              </table>
            </div>
            """;

        var text = $"""
            Merhaba {r.GuestName}, rezervasyonunuz onaylandı.

            Rezervasyon no: #{r.ReservationId}
            Otel: {r.HotelName}
            Oda: {r.RoomName}
            Giriş: {checkIn}
            Çıkış: {checkOut}
            Gece sayısı: {r.Nights}
            Toplam tutar: {price}
            """;

        return (subject, html, text);
    }
}
