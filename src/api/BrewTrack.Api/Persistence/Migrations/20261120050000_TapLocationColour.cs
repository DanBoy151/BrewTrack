using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <summary>
    /// Gives each tap location a card colour for the tap board. Existing locations are given the default palette colours in order,
    /// so the board has colours straight away.
    /// </summary>
    [DbContext(typeof(BrewTrackDb))]
    [Migration("20261120050000_TapLocationColour")]
    public partial class TapLocationColour : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(name: "colour", table: "tap_location", type: "text", nullable: true);
            migrationBuilder.Sql(@"
                UPDATE tap_location t
                SET colour = (ARRAY['#3A86FF', '#FF8C42', '#2BB673', '#B565D9', '#E5484D', '#F2C230', '#14B8A6', '#EC4899'])[1 + ((r.n - 1) % 8)]
                FROM (SELECT id, row_number() OVER (ORDER BY sort_order, created_at) AS n FROM tap_location) r
                WHERE r.id = t.id;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "colour", table: "tap_location");
        }
    }
}
