using Microsoft.EntityFrameworkCore;
using ReservationsApi.Models;

namespace ReservationsApi.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Hotel> Hotels => Set<Hotel>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Reservation> Reservations => Set<Reservation>();

    // Tablo/kolon adları elle snake_case: çakışma kısıtı (ham SQL) bu adlara dayanır.
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Hotel>(e =>
        {
            e.ToTable("hotels");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.City).HasColumnName("city");
            e.Property(x => x.Description).HasColumnName("description");
            e.HasIndex(x => x.City);
            e.HasData(
                new Hotel { Id = 1, Name = "Boğaz Palas Otel", City = "İstanbul", Description = "Boğaz manzaralı, tarihi yarımadaya yürüme mesafesinde şık bir otel." },
                new Hotel { Id = 2, Name = "Akdeniz Sahil Resort", City = "Antalya", Description = "Özel plajı ve açık havuzuyla Akdeniz kıyısında tatil köyü." },
                new Hotel { Id = 3, Name = "Ege Körfez Butik Otel", City = "İzmir", Description = "Kordon'a yakın, körfez manzaralı sakin bir butik otel." });
        });

        b.Entity<Room>(e =>
        {
            e.ToTable("rooms");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.HotelId).HasColumnName("hotel_id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.Capacity).HasColumnName("capacity");
            e.Property(x => x.PricePerNight).HasColumnName("price_per_night").HasColumnType("numeric(10,2)");
            e.HasOne(x => x.Hotel).WithMany().HasForeignKey(x => x.HotelId);
            e.HasData(
                new Room { Id = 1, HotelId = 1, Name = "Standart Oda", Capacity = 2, PricePerNight = 2500m },
                new Room { Id = 2, HotelId = 1, Name = "Deniz Manzaralı Oda", Capacity = 2, PricePerNight = 3500m },
                new Room { Id = 3, HotelId = 1, Name = "Aile Odası", Capacity = 4, PricePerNight = 4500m },
                new Room { Id = 4, HotelId = 1, Name = "Kral Dairesi", Capacity = 3, PricePerNight = 8000m },
                new Room { Id = 5, HotelId = 2, Name = "Bahçe Katı Oda", Capacity = 2, PricePerNight = 2000m },
                new Room { Id = 6, HotelId = 2, Name = "Havuz Başı Oda", Capacity = 3, PricePerNight = 3000m },
                new Room { Id = 7, HotelId = 2, Name = "Aile Süiti", Capacity = 5, PricePerNight = 5000m },
                new Room { Id = 8, HotelId = 3, Name = "Klasik Oda", Capacity = 2, PricePerNight = 1800m },
                new Room { Id = 9, HotelId = 3, Name = "Körfez Manzaralı Oda", Capacity = 2, PricePerNight = 2600m },
                new Room { Id = 10, HotelId = 3, Name = "Çatı Süiti", Capacity = 4, PricePerNight = 4200m });
        });

        b.Entity<Reservation>(e =>
        {
            e.ToTable("reservations");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.RoomId).HasColumnName("room_id");
            e.Property(x => x.GuestName).HasColumnName("guest_name");
            e.Property(x => x.Email).HasColumnName("email");
            // daterange(check_in, check_out) için kolon tipi date olmalı
            e.Property(x => x.CheckIn).HasColumnName("check_in").HasColumnType("date");
            e.Property(x => x.CheckOut).HasColumnName("check_out").HasColumnType("date");
            e.Property(x => x.Status).HasColumnName("status");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasOne<Room>().WithMany().HasForeignKey(x => x.RoomId);
            e.HasIndex(x => x.Email);
        });
    }
}
