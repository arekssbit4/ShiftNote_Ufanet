using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftNote.Api.Migrations
{
    /// <inheritdoc />
    public partial class ContractV04 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Волна v0.3: громкость звука уведомлений за оператором (0..100, 100 — полный уровень
            // встроенного сигнала, 0 — без звука). DEFAULT 40 в ADD COLUMN заодно проставляет 40
            // всем существующим строкам users; тот же дефолт ставят регистрация и инициализатор User.
            migrationBuilder.AddColumn<short>(
                name: "sound_volume",
                table: "users",
                type: "smallint",
                nullable: false,
                defaultValue: (short)40);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Откат необратим: выставленные операторами значения громкости теряются.
            migrationBuilder.DropColumn(
                name: "sound_volume",
                table: "users");
        }
    }
}
