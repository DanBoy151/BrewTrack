using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class KegsAndTaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "keg",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    volume_l = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_keg", x => x.id);
                    table.CheckConstraint("ck_keg_volume", "volume_l > 0");
                });

            migrationBuilder.CreateTable(
                name: "tap_location",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tap_location", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tap_type",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tap_type", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "keg_fill",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    keg_id = table.Column<Guid>(type: "uuid", nullable: false),
                    brew_id = table.Column<Guid>(type: "uuid", nullable: true),
                    label = table.Column<string>(type: "text", nullable: true),
                    volume_l = table.Column<decimal>(type: "numeric(6,2)", precision: 6, scale: 2, nullable: false),
                    filled_week = table.Column<DateOnly>(type: "date", nullable: false),
                    expected_empty_week = table.Column<DateOnly>(type: "date", nullable: true),
                    estimated_empty_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    emptied_week = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "planned"),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_keg_fill", x => x.id);
                    table.CheckConstraint("ck_keg_fill_beer", "brew_id IS NOT NULL OR label IS NOT NULL");
                    table.CheckConstraint("ck_keg_fill_emptied_monday", "emptied_week IS NULL OR extract(isodow from emptied_week) = 1");
                    table.CheckConstraint("ck_keg_fill_emptied_order", "emptied_week IS NULL OR emptied_week >= filled_week");
                    table.CheckConstraint("ck_keg_fill_emptied_state", "(status = 'emptied') = (emptied_week IS NOT NULL)");
                    table.CheckConstraint("ck_keg_fill_expected_monday", "expected_empty_week IS NULL OR extract(isodow from expected_empty_week) = 1");
                    table.CheckConstraint("ck_keg_fill_expected_order", "expected_empty_week IS NULL OR expected_empty_week >= filled_week");
                    table.CheckConstraint("ck_keg_fill_filled_monday", "extract(isodow from filled_week) = 1");
                    table.CheckConstraint("ck_keg_fill_status", "status in ('planned','filled','emptied')");
                    table.CheckConstraint("ck_keg_fill_volume", "volume_l > 0");
                    table.ForeignKey(
                        name: "fk_keg_fill_brew_brew_id",
                        column: x => x.brew_id,
                        principalTable: "brew",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_keg_fill_keg_keg_id",
                        column: x => x.keg_id,
                        principalTable: "keg",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "keg_loan",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    keg_id = table.Column<Guid>(type: "uuid", nullable: false),
                    borrower = table.Column<string>(type: "text", nullable: false),
                    date_out = table.Column<DateOnly>(type: "date", nullable: false),
                    expected_return = table.Column<DateOnly>(type: "date", nullable: false),
                    returned_on = table.Column<DateOnly>(type: "date", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_keg_loan", x => x.id);
                    table.CheckConstraint("ck_keg_loan_expected_return", "expected_return >= date_out");
                    table.CheckConstraint("ck_keg_loan_returned_on", "returned_on IS NULL OR returned_on >= date_out");
                    table.ForeignKey(
                        name: "fk_keg_loan_keg_keg_id",
                        column: x => x.keg_id,
                        principalTable: "keg",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tap",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tap", x => x.id);
                    table.ForeignKey(
                        name: "fk_tap_tap_location_location_id",
                        column: x => x.location_id,
                        principalTable: "tap_location",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tap_tap_type_type_id",
                        column: x => x.type_id,
                        principalTable: "tap_type",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tap_assignment",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tap_id = table.Column<Guid>(type: "uuid", nullable: false),
                    keg_fill_id = table.Column<Guid>(type: "uuid", nullable: false),
                    from_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    to_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tap_assignment", x => x.id);
                    table.CheckConstraint("ck_tap_assignment_period", "to_at IS NULL OR to_at >= from_at");
                    table.ForeignKey(
                        name: "fk_tap_assignment_keg_fill_keg_fill_id",
                        column: x => x.keg_fill_id,
                        principalTable: "keg_fill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tap_assignment_tap_tap_id",
                        column: x => x.tap_id,
                        principalTable: "tap",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "tap_queue_item",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tap_id = table.Column<Guid>(type: "uuid", nullable: false),
                    brew_id = table.Column<Guid>(type: "uuid", nullable: false),
                    keg_fill_id = table.Column<Guid>(type: "uuid", nullable: true),
                    indicative_date = table.Column<DateOnly>(type: "date", nullable: true),
                    sort_order = table.Column<int>(type: "integer", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tap_queue_item", x => x.id);
                    table.ForeignKey(
                        name: "fk_tap_queue_item_brew_brew_id",
                        column: x => x.brew_id,
                        principalTable: "brew",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tap_queue_item_keg_fill_keg_fill_id",
                        column: x => x.keg_fill_id,
                        principalTable: "keg_fill",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_tap_queue_item_tap_tap_id",
                        column: x => x.tap_id,
                        principalTable: "tap",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_keg_fill_brew_id",
                table: "keg_fill",
                column: "brew_id");

            migrationBuilder.CreateIndex(
                name: "ix_keg_fill_keg_id_filled_week",
                table: "keg_fill",
                columns: new[] { "keg_id", "filled_week" });

            migrationBuilder.CreateIndex(
                name: "ux_keg_loan_one_open",
                table: "keg_loan",
                column: "keg_id",
                unique: true,
                filter: "returned_on IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tap_location_id",
                table: "tap",
                column: "location_id");

            migrationBuilder.CreateIndex(
                name: "ix_tap_type_id",
                table: "tap",
                column: "type_id");

            migrationBuilder.CreateIndex(
                name: "ux_tap_assignment_one_per_tap",
                table: "tap_assignment",
                column: "tap_id",
                unique: true,
                filter: "to_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_tap_assignment_one_tap_per_fill",
                table: "tap_assignment",
                column: "keg_fill_id",
                unique: true,
                filter: "to_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_tap_queue_item_brew_id",
                table: "tap_queue_item",
                column: "brew_id");

            migrationBuilder.CreateIndex(
                name: "ix_tap_queue_item_keg_fill_id",
                table: "tap_queue_item",
                column: "keg_fill_id");

            migrationBuilder.CreateIndex(
                name: "ix_tap_queue_item_tap_id",
                table: "tap_queue_item",
                column: "tap_id");

            // Names are unique among active rows only, ignoring case (Data Model, section 1). EF cannot express these indexes.
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_keg_name_active ON keg (lower(name)) WHERE retired_at IS NULL;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tap_location_name_active ON tap_location (lower(name)) WHERE retired_at IS NULL;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tap_type_name_active ON tap_type (lower(name)) WHERE retired_at IS NULL;");
            migrationBuilder.Sql("CREATE UNIQUE INDEX ux_tap_name_active ON tap (lower(name)) WHERE retired_at IS NULL;");

            // A queue position is unique per tap. Deferrable, so a reorder can renumber rows inside one transaction (Data Model, section 6.4).
            migrationBuilder.Sql(
                "ALTER TABLE tap_queue_item ADD CONSTRAINT ux_tap_queue_item_order UNIQUE (tap_id, sort_order) DEFERRABLE INITIALLY DEFERRED;");

            // The tap types every installation starts with (Data Model, section 6.1). They stay editable like any other.
            migrationBuilder.Sql("""
                INSERT INTO tap_type (id, name, sort_order, retired_at, created_at, updated_at) VALUES
                  ('0198a000-0000-7000-8000-000000000001', 'Normal', 0, NULL, now(), now()),
                  ('0198a000-0000-7000-8000-000000000002', 'Side pour', 1, NULL, now(), now()),
                  ('0198a000-0000-7000-8000-000000000003', 'Beer engine', 2, NULL, now(), now()),
                  ('0198a000-0000-7000-8000-000000000004', 'Flow control', 3, NULL, now(), now());
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE tap_queue_item DROP CONSTRAINT IF EXISTS ux_tap_queue_item_order;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_keg_name_active;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_tap_location_name_active;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_tap_type_name_active;");
            migrationBuilder.Sql("DROP INDEX IF EXISTS ux_tap_name_active;");

            migrationBuilder.DropTable(
                name: "keg_loan");

            migrationBuilder.DropTable(
                name: "tap_assignment");

            migrationBuilder.DropTable(
                name: "tap_queue_item");

            migrationBuilder.DropTable(
                name: "keg_fill");

            migrationBuilder.DropTable(
                name: "tap");

            migrationBuilder.DropTable(
                name: "keg");

            migrationBuilder.DropTable(
                name: "tap_location");

            migrationBuilder.DropTable(
                name: "tap_type");
        }
    }
}
