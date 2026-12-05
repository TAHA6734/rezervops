using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace ReservationsApi.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "hotels",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    name = table.Column<string>(type: "text", nullable: false),
                    city = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_hotels", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rooms",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    hotel_id = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    capacity = table.Column<int>(type: "integer", nullable: false),
                    price_per_night = table.Column<decimal>(type: "numeric(10,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rooms", x => x.id);
                    table.ForeignKey(
                        name: "FK_rooms_hotels_hotel_id",
                        column: x => x.hotel_id,
                        principalTable: "hotels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "reservations",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    room_id = table.Column<int>(type: "integer", nullable: false),
                    guest_name = table.Column<string>(type: "text", nullable: false),
                    email = table.Column<string>(type: "text", nullable: false),
                    check_in = table.Column<DateOnly>(type: "date", nullable: false),
                    check_out = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_reservations", x => x.id);
                    table.ForeignKey(
                        name: "FK_reservations_rooms_room_id",
                        column: x => x.room_id,
                        principalTable: "rooms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "hotels",
                columns: new[] { "id", "city", "description", "name" },
                values: new object[,]
                {
                    { 1, "İstanbul", "Boğaz manzaralı, tarihi yarımadaya yürüme mesafesinde şık bir otel.", "Boğaz Palas Otel" },
                    { 2, "Antalya", "Özel plajı ve açık havuzuyla Akdeniz kıyısında tatil köyü.", "Akdeniz Sahil Resort" },
                    { 3, "İzmir", "Kordon'a yakın, körfez manzaralı sakin bir butik otel.", "Ege Körfez Butik Otel" }
                });

            migrationBuilder.InsertData(
                table: "rooms",
                columns: new[] { "id", "capacity", "hotel_id", "name", "price_per_night" },
                values: new object[,]
                {
                    { 1, 2, 1, "Standart Oda", 2500m },
                    { 2, 2, 1, "Deniz Manzaralı Oda", 3500m },
                    { 3, 4, 1, "Aile Odası", 4500m },
                    { 4, 3, 1, "Kral Dairesi", 8000m },
                    { 5, 2, 2, "Bahçe Katı Oda", 2000m },
                    { 6, 3, 2, "Havuz Başı Oda", 3000m },
                    { 7, 5, 2, "Aile Süiti", 5000m },
                    { 8, 2, 3, "Klasik Oda", 1800m },
                    { 9, 2, 3, "Körfez Manzaralı Oda", 2600m },
                    { 10, 4, 3, "Çatı Süiti", 4200m }
                });

            migrationBuilder.CreateIndex(
                name: "IX_hotels_city",
                table: "hotels",
                column: "city");

            migrationBuilder.CreateIndex(
                name: "IX_reservations_email",
                table: "reservations",
                column: "email");

            migrationBuilder.CreateIndex(
                name: "IX_reservations_room_id",
                table: "reservations",
                column: "room_id");

            migrationBuilder.CreateIndex(
                name: "IX_rooms_hotel_id",
                table: "rooms",
                column: "hotel_id");
            // Çakışma koruması: aynı oda için Active rezervasyonların tarih aralıkları [giriş, çıkış) çakışamaz
            migrationBuilder.Sql("CREATE EXTENSION IF NOT EXISTS btree_gist;");
            migrationBuilder.Sql(@"ALTER TABLE reservations ADD CONSTRAINT no_overlapping_reservations
                EXCLUDE USING gist (room_id WITH =, daterange(check_in, check_out) WITH &&)
                WHERE (status = 'Active');");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE reservations DROP CONSTRAINT no_overlapping_reservations;");

            migrationBuilder.DropTable(
                name: "reservations");

            migrationBuilder.DropTable(
                name: "rooms");

            migrationBuilder.DropTable(
                name: "hotels");
        }
    }
}
