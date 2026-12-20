using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftNote.Api.Migrations
{
    /// <inheritdoc />
    public partial class ContractV05Admin : Migration
    {
        // BCrypt-хеш пароля 'admin' (work factor 12, тот же, что в AuthService). Хеш несекретен в смысле алгоритма,
        // но это учётные данные встроенного администратора: пароль admin/admin — стартовый, меняется через админку/API.
        private const string SeedAdminPasswordHash = "$2a$12$ZUpArrbOuq6zieruIUJk8.Kmwht3d5TBggFHdrhiwIahkP76zpVx6";

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Волна v0.5 «Админка»: роль учётной записи. DEFAULT 'operator' в ADD COLUMN заодно проставляет
            // операторов всем существующим строкам users; тот же дефолт ставят регистрация и инициализатор User.
            migrationBuilder.AddColumn<string>(
                name: "role",
                table: "users",
                type: "varchar(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "operator");

            // Сид встроенного администратора: login='admin' (нормализован в нижний регистр), name='Администратор',
            // role='admin', пароль 'admin' (bcrypt, work factor 12), created_at = UTC now; остальные колонки
            // получают DEFAULT БД (next_ticket_no=1, sound_volume=40, lunch_start/lunch_end=NULL).
            // INSERT ... WHERE NOT EXISTS идемпотентен: повторный Up или уже существующий login='admin' не ломают миграцию.
            migrationBuilder.Sql(
                "INSERT INTO `users` (`login`, `password_hash`, `name`, `role`, `created_at`) " +
                "SELECT 'admin', '" + SeedAdminPasswordHash + "', 'Администратор', 'admin', UTC_TIMESTAMP(6) FROM DUAL " +
                "WHERE NOT EXISTS (SELECT 1 FROM `users` WHERE `login` = 'admin')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Удаляем только сид-админа (login='admin' AND role='admin'); его заметки, теги и refresh-токены
            // уходят каскадом fk_notes_owner / fk_user_tags_owner / fk_refresh_tokens_user.
            migrationBuilder.Sql("DELETE FROM `users` WHERE `login` = 'admin' AND `role` = 'admin'");

            // Колонка role удаляется: роли всех остальных пользователей теряются.
            migrationBuilder.DropColumn(
                name: "role",
                table: "users");
        }
    }
}
