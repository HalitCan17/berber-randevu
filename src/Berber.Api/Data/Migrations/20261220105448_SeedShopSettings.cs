using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Berber.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class SeedShopSettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "shop_settings",
                columns: new[] { "id", "address", "booking_horizon_days", "cancellation_cutoff_hours", "min_lead_minutes", "name", "phone", "retention_months", "time_zone_id" },
                values: new object[] { 1, null, 30, 2, 30, "Berber Dükkânı", null, 12, "Europe/Istanbul" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "shop_settings",
                keyColumn: "id",
                keyValue: 1);
        }
    }
}
