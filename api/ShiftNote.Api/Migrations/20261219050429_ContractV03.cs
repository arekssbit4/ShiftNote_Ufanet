using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftNote.Api.Migrations
{
    /// <inheritdoc />
    public partial class ContractV03 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<TimeSpan>(
                name: "lunch_end",
                table: "users",
                type: "time",
                nullable: true);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "lunch_start",
                table: "users",
                type: "time",
                nullable: true);

            // Волна v0.3 «Обед»: всем существующим операторам проставляем 14:00–15:00 —
            // тот же дефолт, что получают новые пользователи при регистрации (AuthService.RegisterAsync).
            migrationBuilder.Sql("UPDATE `users` SET `lunch_start` = '14:00:00', `lunch_end` = '15:00:00'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "lunch_end",
                table: "users");

            migrationBuilder.DropColumn(
                name: "lunch_start",
                table: "users");
        }
    }
}
