using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Competitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "competition",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    location = table.Column<string>(type: "text", nullable: true),
                    website = table.Column<string>(type: "text", nullable: true),
                    entry_fee = table.Column<decimal>(type: "numeric(8,2)", precision: 8, scale: 2, nullable: true),
                    fee_currency = table.Column<string>(type: "text", nullable: true),
                    max_entries = table.Column<int>(type: "integer", nullable: true),
                    shipping_details = table.Column<string>(type: "text", nullable: true),
                    eligible_styles = table.Column<string>(type: "text", nullable: true),
                    entry_deadline = table.Column<DateOnly>(type: "date", nullable: true),
                    judging_date = table.Column<DateOnly>(type: "date", nullable: true),
                    shipping_deadline = table.Column<DateOnly>(type: "date", nullable: true),
                    condition_by = table.Column<DateOnly>(type: "date", nullable: true),
                    condition_by_is_manual = table.Column<bool>(type: "boolean", nullable: false),
                    brew_by = table.Column<DateOnly>(type: "date", nullable: true),
                    brew_by_is_manual = table.Column<bool>(type: "boolean", nullable: false),
                    counts_toward_boty = table.Column<bool>(type: "boolean", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_competition", x => x.id);
                    table.CheckConstraint("ck_competition_fee", "entry_fee IS NULL OR entry_fee >= 0");
                    table.CheckConstraint("ck_competition_max_entries", "max_entries IS NULL OR max_entries > 0");
                });

            migrationBuilder.CreateTable(
                name: "notification",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    source_type = table.Column<string>(type: "text", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    detail = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    shown_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_notification", x => x.id);
                    table.CheckConstraint("ck_notification_kind", "kind in ('brew_by','condition_by','package_by','entry_deadline','shipping_deadline','keg_loan_return')");
                });

            migrationBuilder.CreateTable(
                name: "competition_entry",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    competition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    brew_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    medal = table.Column<string>(type: "text", nullable: true),
                    placing = table.Column<int>(type: "integer", nullable: true),
                    score = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: true),
                    result_notes = table.Column<string>(type: "text", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_competition_entry", x => x.id);
                    table.CheckConstraint("ck_competition_entry_medal", "medal IS NULL OR medal in ('gold','silver','bronze')");
                    table.CheckConstraint("ck_competition_entry_result_judged", "status = 'judged' OR (medal IS NULL AND \"placing\" IS NULL AND score IS NULL AND result_notes IS NULL)");
                    table.CheckConstraint("ck_competition_entry_status", "status in ('planned','entered','judged')");
                    table.ForeignKey(
                        name: "fk_competition_entry_brew_brew_id",
                        column: x => x.brew_id,
                        principalTable: "brew",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_competition_entry_competition_competition_id",
                        column: x => x.competition_id,
                        principalTable: "competition",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "scoresheet_link",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                    url = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_scoresheet_link", x => x.id);
                    table.ForeignKey(
                        name: "fk_scoresheet_link_competition_entry_entry_id",
                        column: x => x.entry_id,
                        principalTable: "competition_entry",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_competition_entry_brew_id",
                table: "competition_entry",
                column: "brew_id");

            migrationBuilder.CreateIndex(
                name: "ix_competition_entry_competition_id",
                table: "competition_entry",
                column: "competition_id");

            migrationBuilder.CreateIndex(
                name: "ux_notification_deadline",
                table: "notification",
                columns: new[] { "kind", "source_id", "due_date" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_scoresheet_link_entry_id_url",
                table: "scoresheet_link",
                columns: new[] { "entry_id", "url" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "notification");

            migrationBuilder.DropTable(
                name: "scoresheet_link");

            migrationBuilder.DropTable(
                name: "competition_entry");

            migrationBuilder.DropTable(
                name: "competition");
        }
    }
}
