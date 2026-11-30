using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SDAHymns.Core.Migrations
{
    /// <inheritdoc />
    public partial class QueuesKeptByThemselves : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAutomatic",
                table: "ServicePlans",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_ServicePlans_IsAutomatic_UpdatedAt",
                table: "ServicePlans",
                columns: new[] { "IsAutomatic", "UpdatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ServicePlans_IsAutomatic_UpdatedAt",
                table: "ServicePlans");

            migrationBuilder.DropColumn(
                name: "IsAutomatic",
                table: "ServicePlans");
        }
    }
}
