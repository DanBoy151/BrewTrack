using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Brews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "fermenter",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    capacity_l = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: false),
                    pressure_capable = table.Column<bool>(type: "boolean", nullable: false),
                    temp_controlled = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_fermenter", x => x.id);
                    table.CheckConstraint("ck_fermenter_capacity", "capacity_l > 0");
                });

            migrationBuilder.CreateTable(
                name: "brew",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    style = table.Column<string>(type: "text", nullable: true),
                    colour = table.Column<string>(type: "char(7)", nullable: false),
                    fermenter_id = table.Column<Guid>(type: "uuid", nullable: true),
                    start_week = table.Column<DateOnly>(type: "date", nullable: true),
                    duration_weeks = table.Column<int>(type: "integer", nullable: true),
                    volume_l = table.Column<decimal>(type: "numeric(7,2)", precision: 7, scale: 2, nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    source = table.Column<string>(type: "text", nullable: false, defaultValue: "planned"),
                    bf_batch_id = table.Column<string>(type: "text", nullable: true),
                    bf_recipe_id = table.Column<string>(type: "text", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_brew", x => x.id);
                    table.CheckConstraint("ck_brew_colour", "colour ~ '^#[0-9A-Fa-f]{6}$'");
                    table.CheckConstraint("ck_brew_duration", "duration_weeks IS NULL OR duration_weeks >= 1");
                    table.CheckConstraint("ck_brew_slot_all_or_nothing", "(fermenter_id IS NULL AND start_week IS NULL AND duration_weeks IS NULL) OR (fermenter_id IS NOT NULL AND start_week IS NOT NULL AND duration_weeks IS NOT NULL)");
                    table.CheckConstraint("ck_brew_source", "source in ('planned','from_batch')");
                    table.CheckConstraint("ck_brew_start_week_monday", "start_week IS NULL OR extract(isodow from start_week) = 1");
                    table.CheckConstraint("ck_brew_volume", "volume_l IS NULL OR volume_l > 0");
                    table.ForeignKey(
                        name: "fk_brew_fermenter_fermenter_id",
                        column: x => x.fermenter_id,
                        principalTable: "fermenter",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_brew_bf_batch_id",
                table: "brew",
                column: "bf_batch_id",
                unique: true,
                filter: "bf_batch_id IS NOT NULL AND deleted_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_brew_fermenter_id_start_week",
                table: "brew",
                columns: new[] { "fermenter_id", "start_week" });

            // Name is unique among active fermenters only, ignoring case (Data Model, section 1). EF cannot express this index.
            migrationBuilder.Sql(
                "CREATE UNIQUE INDEX ux_fermenter_name_active ON fermenter (lower(name)) WHERE retired_at IS NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_fermenter_name_active;");

            migrationBuilder.DropTable(
                name: "brew");

            migrationBuilder.DropTable(
                name: "fermenter");
        }
    }
}
