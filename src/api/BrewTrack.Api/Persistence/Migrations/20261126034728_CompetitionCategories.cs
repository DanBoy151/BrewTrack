using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CompetitionCategories : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "style",
                table: "competition_entry",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "categories",
                table: "competition",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "style",
                table: "competition_entry");

            migrationBuilder.DropColumn(
                name: "categories",
                table: "competition");
        }
    }
}
