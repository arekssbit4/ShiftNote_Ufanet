using System;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftNote.Api.Migrations
{
    /// <inheritdoc />
    public partial class ContractV02 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "next_ticket_no",
                table: "users",
                type: "int",
                nullable: false,
                defaultValue: 1);

            // Перенумерация существующих заметок 1..N у каждого владельца до смены типа ticket_no VARCHAR -> INT.
            migrationBuilder.Sql(@"
UPDATE `notes` n
JOIN (
    SELECT `id`, ROW_NUMBER() OVER (PARTITION BY `owner_id` ORDER BY `created_at`, `id`) AS rn
    FROM `notes`
) t ON t.`id` = n.`id`
SET n.`ticket_no` = CAST(t.rn AS CHAR)");

            migrationBuilder.Sql(@"
UPDATE `users` u
JOIN (
    SELECT `owner_id`, MAX(CAST(`ticket_no` AS UNSIGNED)) AS max_no
    FROM `notes`
    GROUP BY `owner_id`
) m ON m.`owner_id` = u.`id`
SET u.`next_ticket_no` = m.max_no + 1");

            migrationBuilder.DropColumn(
                name: "phone",
                table: "notes");

            migrationBuilder.DropColumn(
                name: "subscriber_name",
                table: "notes");

            migrationBuilder.AlterColumn<int>(
                name: "ticket_no",
                table: "notes",
                type: "int",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(32)",
                oldMaxLength: 32)
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AlterColumn<string>(
                name: "tag",
                table: "notes",
                type: "varchar(64)",
                maxLength: 64,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "enum('avaria','oplata','nastroika','zhaloba','drugoe')")
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "user_tags",
                columns: table => new
                {
                    id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySql:ValueGenerationStrategy", MySqlValueGenerationStrategy.IdentityColumn),
                    owner_id = table.Column<int>(type: "int", nullable: false),
                    name = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    color = table.Column<string>(type: "char(7)", fixedLength: true, maxLength: 7, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    created_at = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_tags", x => x.id);
                    table.ForeignKey(
                        name: "fk_user_tags_owner",
                        column: x => x.owner_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "ux_notes_owner_ticket",
                table: "notes",
                columns: new[] { "owner_id", "ticket_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_user_tags_owner_name",
                table: "user_tags",
                columns: new[] { "owner_id", "name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "user_tags");

            migrationBuilder.DropIndex(
                name: "ux_notes_owner_ticket",
                table: "notes");

            migrationBuilder.DropColumn(
                name: "next_ticket_no",
                table: "users");

            migrationBuilder.AlterColumn<string>(
                name: "ticket_no",
                table: "notes",
                type: "varchar(32)",
                maxLength: 32,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.Sql("UPDATE `notes` SET `tag` = 'drugoe' WHERE `tag` NOT IN ('avaria','oplata','nastroika','zhaloba','drugoe')");

            migrationBuilder.AlterColumn<string>(
                name: "tag",
                table: "notes",
                type: "enum('avaria','oplata','nastroika','zhaloba','drugoe')",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "varchar(64)",
                oldMaxLength: 64)
                .Annotation("MySql:CharSet", "utf8mb4")
                .OldAnnotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "phone",
                table: "notes",
                type: "varchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.AddColumn<string>(
                name: "subscriber_name",
                table: "notes",
                type: "varchar(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "")
                .Annotation("MySql:CharSet", "utf8mb4");
        }
    }
}
