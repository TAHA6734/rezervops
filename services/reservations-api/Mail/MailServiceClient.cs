namespace ReservationsApi.Mail;

// mail-service-api'nin POST /api/mail/reservation-confirmation gövdesi (alanlar sözleşmedir)
public record ReservationMailRequest(
    int ReservationId, string GuestName, string Email, string HotelName, string RoomName,
    DateOnly CheckIn, DateOnly CheckOut, int Nights, decimal TotalPrice);

// Typed client: HttpClient'ı IHttpClientFactory yönetir (BaseAddress/Timeout Program.cs'te)
public class MailServiceClient(HttpClient http, ILogger<MailServiceClient> log)
{
    // Mail hatası rezervasyonu bozmaz: asla fırlatmaz, sadece warning loglar.
    public async Task SendConfirmationAsync(ReservationMailRequest req)
    {
        try
        {
            using var resp = await http.PostAsJsonAsync("/api/mail/reservation-confirmation", req);
            if (!resp.IsSuccessStatusCode)
                log.LogWarning("Rezervasyon {ReservationId} için onay maili gönderilemedi: mail servisi {StatusCode} döndü",
                    req.ReservationId, (int)resp.StatusCode);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // TaskCanceledException = 3 sn timeout aşıldı
            log.LogWarning(ex, "Rezervasyon {ReservationId} için onay maili gönderilemedi", req.ReservationId);
        }
    }
}
