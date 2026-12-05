namespace ReservationsApi.Models;

public class Hotel
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string City { get; set; } = "";
    public string Description { get; set; } = "";
}

public class Room
{
    public int Id { get; set; }
    public int HotelId { get; set; }
    public Hotel? Hotel { get; set; }
    public string Name { get; set; } = "";
    public int Capacity { get; set; }
    public decimal PricePerNight { get; set; }
}

public class Reservation
{
    public int Id { get; set; }
    public int RoomId { get; set; }
    public string GuestName { get; set; } = "";
    public string Email { get; set; } = "";
    public DateOnly CheckIn { get; set; }
    public DateOnly CheckOut { get; set; }
    /// <summary>"Active" veya "Cancelled"</summary>
    public string Status { get; set; } = "Active";
    public DateTime CreatedAt { get; set; }
}

// API sözleşmesi (frontend bunlara bağlanır): EF entity'leri ve navigation property'ler JSON'a çıkmaz
public record HotelDto(int Id, string Name, string City, string Description);
public record RoomDto(int Id, int HotelId, string HotelName, string Name, int Capacity, decimal PricePerNight);
public record ReservationDto(int Id, int RoomId, string GuestName, string Email, DateOnly CheckIn, DateOnly CheckOut, string Status, DateTime CreatedAt)
{
    public static ReservationDto From(Reservation r) =>
        new(r.Id, r.RoomId, r.GuestName, r.Email, r.CheckIn, r.CheckOut, r.Status, r.CreatedAt);
}

public record CreateReservationRequest(int RoomId, string GuestName, string Email, DateOnly CheckIn, DateOnly CheckOut);
