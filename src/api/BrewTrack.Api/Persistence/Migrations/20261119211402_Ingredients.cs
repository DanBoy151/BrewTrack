using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BrewTrack.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Ingredients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ingredient_group",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ingredient_group", x => x.id);
                    table.CheckConstraint("ck_ingredient_group_category", "category in ('malt','hop','yeast','adjunct','style')");
                });

            migrationBuilder.CreateTable(
                name: "ingredient_usage",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<string>(type: "text", nullable: false),
                    line_no = table.Column<int>(type: "integer", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    amount = table.Column<double>(type: "double precision", nullable: false),
                    unit = table.Column<string>(type: "text", nullable: false),
                    source_amount = table.Column<double>(type: "double precision", nullable: false),
                    source_unit = table.Column<string>(type: "text", nullable: true),
                    inventory_id = table.Column<string>(type: "text", nullable: true),
                    local = table.Column<bool>(type: "boolean", nullable: false),
                    derived_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ingredient_usage", x => x.id);
                    table.CheckConstraint("ck_ingredient_usage_category", "category in ('malt','hop','yeast','adjunct')");
                });

            migrationBuilder.CreateTable(
                name: "ingredient_alias",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ingredient_alias", x => x.id);
                    table.CheckConstraint("ck_ingredient_alias_category", "category in ('malt','hop','yeast','adjunct','style')");
                    table.ForeignKey(
                        name: "fk_ingredient_alias_ingredient_group_group_id",
                        column: x => x.group_id,
                        principalTable: "ingredient_group",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_ingredient_alias_category_key",
                table: "ingredient_alias",
                columns: new[] { "category", "key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ingredient_alias_group_id",
                table: "ingredient_alias",
                column: "group_id");

            migrationBuilder.CreateIndex(
                name: "ix_ingredient_group_category_name",
                table: "ingredient_group",
                columns: new[] { "category", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ingredient_usage_batch_id",
                table: "ingredient_usage",
                column: "batch_id");

            migrationBuilder.CreateIndex(
                name: "ix_ingredient_usage_category_key",
                table: "ingredient_usage",
                columns: new[] { "category", "key" });

            // Hop spellings seen in the Brewfather spike (Findings, Q6): the same hop under more than one name. Malts are left alone,
            // because different malts share base names and merging them is the user's call (D4).
            var seeds = new (string Group, string[] Keys)[]
            {
                ("Fuggle", ["fuggle", "fuggles"]),
                ("Styrian Goldings", ["styrian goldings", "styrian golding", "savinja golding"]),
                ("Hallertauer Hersbrucker", ["hallertauer hersbrucker", "hersbrucker"]),
                ("Amarillo", ["amarillo", "amarillo gr vgxp01"]),
                ("Columbus", ["columbus", "columbus tomahawk zeus", "ctz"]),
            };
            for (var g = 0; g < seeds.Length; g++)
            {
                var groupId = new Guid(0x5eed0000, 0, 0x7000, 0x80, 0, 0, 0, 0, 0, 0, (byte)(g + 1));
                migrationBuilder.Sql($"INSERT INTO ingredient_group (id, category, name, created_at, updated_at) VALUES ('{groupId}', 'hop', '{seeds[g].Group}', now(), now());");
                for (var a = 0; a < seeds[g].Keys.Length; a++)
                {
                    var aliasId = new Guid(0x5eed0001, 0, 0x7000, 0x80, 0, 0, 0, 0, 0, (byte)(g + 1), (byte)(a + 1));
                    migrationBuilder.Sql($"INSERT INTO ingredient_alias (id, category, key, group_id, created_at, updated_at) VALUES ('{aliasId}', 'hop', '{seeds[g].Keys[a]}', '{groupId}', now(), now());");
                }
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ingredient_alias");

            migrationBuilder.DropTable(
                name: "ingredient_usage");

            migrationBuilder.DropTable(
                name: "ingredient_group");
        }
    }
}
