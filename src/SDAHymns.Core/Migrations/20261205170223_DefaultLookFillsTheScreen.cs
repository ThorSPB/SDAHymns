using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SDAHymns.Core.Migrations
{
    /// <inheritdoc />
    public partial class DefaultLookFillsTheScreen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 7,
                columns: new[] { "MarginBottom", "MarginLeft", "MarginRight", "MarginTop" },
                values: new object[] { 0, 0, 0, 0 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "DisplayProfiles",
                keyColumn: "Id",
                keyValue: 7,
                columns: new[] { "MarginBottom", "MarginLeft", "MarginRight", "MarginTop" },
                values: new object[] { 80, 120, 120, 80 });
        }
    }
}
