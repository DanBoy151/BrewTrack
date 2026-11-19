using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Brewfather : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bf_batch",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    batch_no = table.Column<int>(type: "integer", nullable: true),
                    name = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    hidden = table.Column<bool>(type: "boolean", nullable: false),
                    archived = table.Column<bool>(type: "boolean", nullable: false),
                    brew_date = table.Column<DateOnly>(type: "date", nullable: true),
                    bottling_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    recipe_id = table.Column<string>(type: "text", nullable: true),
                    style_name = table.Column<string>(type: "text", nullable: true),
                    style_category = table.Column<string>(type: "text", nullable: true),
                    style_category_number = table.Column<string>(type: "text", nullable: true),
                    style_letter = table.Column<string>(type: "text", nullable: true),
                    style_guide = table.Column<string>(type: "text", nullable: true),
                    batch_size_l = table.Column<double>(type: "double precision", nullable: true),
                    estimated_og = table.Column<double>(type: "double precision", nullable: true),
                    estimated_fg = table.Column<double>(type: "double precision", nullable: true),
                    estimated_ibu = table.Column<double>(type: "double precision", nullable: true),
                    estimated_colour = table.Column<double>(type: "double precision", nullable: true),
                    measured_og = table.Column<double>(type: "double precision", nullable: true),
                    measured_abv = table.Column<double>(type: "double precision", nullable: true),
                    rev = table.Column<string>(type: "text", nullable: false),
                    timestamp_ms = table.Column<long>(type: "bigint", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    ingredients = table.Column<string>(type: "jsonb", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bf_batch", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "bf_inventory_item",
                columns: table => new
                {
                    type = table.Column<string>(type: "text", nullable: false),
                    id = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    amount = table.Column<double>(type: "double precision", nullable: true),
                    unit = table.Column<string>(type: "text", nullable: true),
                    raw = table.Column<string>(type: "jsonb", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bf_inventory_item", x => new { x.type, x.id });
                });

            migrationBuilder.CreateTable(
                name: "bf_raw_snapshot",
                columns: table => new
                {
                    entity_type = table.Column<string>(type: "text", nullable: false),
                    entity_id = table.Column<string>(type: "text", nullable: false),
                    raw = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bf_raw_snapshot", x => new { x.entity_type, x.entity_id });
                });

            migrationBuilder.CreateTable(
                name: "bf_reading",
                columns: table => new
                {
                    batch_id = table.Column<string>(type: "text", nullable: false),
                    readings = table.Column<string>(type: "jsonb", nullable: false),
                    fetched_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bf_reading", x => x.batch_id);
                });

            migrationBuilder.CreateTable(
                name: "bf_recipe",
                columns: table => new
                {
                    id = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    style_name = table.Column<string>(type: "text", nullable: true),
                    style_category = table.Column<string>(type: "text", nullable: true),
                    style_category_number = table.Column<string>(type: "text", nullable: true),
                    style_letter = table.Column<string>(type: "text", nullable: true),
                    style_guide = table.Column<string>(type: "text", nullable: true),
                    batch_size_l = table.Column<double>(type: "double precision", nullable: true),
                    og = table.Column<double>(type: "double precision", nullable: true),
                    fg = table.Column<double>(type: "double precision", nullable: true),
                    abv = table.Column<double>(type: "double precision", nullable: true),
                    ibu = table.Column<double>(type: "double precision", nullable: true),
                    colour = table.Column<double>(type: "double precision", nullable: true),
                    rev = table.Column<string>(type: "text", nullable: false),
                    timestamp_ms = table.Column<long>(type: "bigint", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    ingredients = table.Column<string>(type: "jsonb", nullable: false),
                    synced_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_bf_recipe", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "override",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entity_type = table.Column<string>(type: "text", nullable: false),
                    entity_id = table.Column<string>(type: "text", nullable: false),
                    field = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<string>(type: "text", nullable: false),
                    upstream_value = table.Column<string>(type: "text", nullable: true),
                    drift_value = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_override", x => x.id);
                    table.CheckConstraint("ck_override_entity_type", "entity_type in ('bf_batch','bf_recipe')");
                });

            migrationBuilder.CreateTable(
                name: "provider_health",
                columns: table => new
                {
                    provider_id = table.Column<string>(type: "text", nullable: false),
                    state = table.Column<string>(type: "text", nullable: false),
                    last_success_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_error = table.Column<string>(type: "text", nullable: true),
                    consecutive_failures = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_provider_health", x => x.provider_id);
                    table.CheckConstraint("ck_provider_health_state", "state in ('unknown','healthy','degraded','down','unconfigured')");
                });

            migrationBuilder.CreateIndex(
                name: "ix_bf_batch_recipe_id",
                table: "bf_batch",
                column: "recipe_id");

            migrationBuilder.CreateIndex(
                name: "ix_bf_batch_status",
                table: "bf_batch",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "ix_override_entity_type_entity_id_field",
                table: "override",
                columns: new[] { "entity_type", "entity_id", "field" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bf_batch");

            migrationBuilder.DropTable(
                name: "bf_inventory_item");

            migrationBuilder.DropTable(
                name: "bf_raw_snapshot");

            migrationBuilder.DropTable(
                name: "bf_reading");

            migrationBuilder.DropTable(
                name: "bf_recipe");

            migrationBuilder.DropTable(
                name: "override");

            migrationBuilder.DropTable(
                name: "provider_health");
        }
    }
}
