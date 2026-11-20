using BrewTrack.Api.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <summary>
    /// A tap is identified by its name together with its location, so two locations can each have a "Tap 1". The old index made the
    /// name unique across the whole house. This index is raw SQL (as the original was), so the model snapshot does not change.
    /// </summary>
    [DbContext(typeof(BrewTrackDb))]
    [Migration("20261120040000_TapNameByLocation")]
    public partial class TapNameByLocation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_tap_name_active;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tap_name_active ON tap (location_id, lower(name)) WHERE retired_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_tap_name_active;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tap_name_active ON tap (lower(name)) WHERE retired_at IS NULL;");
        }
    }
}
