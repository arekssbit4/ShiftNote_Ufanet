using Microsoft.EntityFrameworkCore;
using ShiftNote.Api.Domain;

namespace ShiftNote.Api.Data;

public sealed class ShiftNoteDb(DbContextOptions<ShiftNoteDb> options) : DbContext(options)
{
    public const string StatusColumnType = "enum('open','done')";
    public const string CbStateColumnType = "enum('none','pending','done','missed')";

    public DbSet<User> Users => Set<User>();
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<UserTag> UserTags => Set<UserTag>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var users = modelBuilder.Entity<User>();
        users.ToTable("users");
        users.HasKey(u => u.Id);
        users.Property(u => u.Id).HasColumnName("id");
        users.Property(u => u.Login).HasColumnName("login").HasMaxLength(64).IsRequired();
        users.Property(u => u.PasswordHash).HasColumnName("password_hash").HasMaxLength(255).IsRequired();
        users.Property(u => u.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
        // Роль учётной записи (v0.5): VARCHAR(16) NOT NULL DEFAULT 'operator' ('operator' | 'admin').
        users.Property(u => u.Role).HasColumnName("role").HasMaxLength(16)
            .HasDefaultValue(UserRoles.Operator).IsRequired();
        users.Property(u => u.NextTicketNo).HasColumnName("next_ticket_no").HasDefaultValue(1).IsRequired();
        // Личный обед оператора (v0.3): TIME NULL в локальном времени оператора; оба NULL — обед не учитывается.
        users.Property(u => u.LunchStart).HasColumnName("lunch_start").HasColumnType("time");
        users.Property(u => u.LunchEnd).HasColumnName("lunch_end").HasColumnType("time");
        // Громкость звука уведомлений (v0.3): SMALLINT NOT NULL DEFAULT 40.
        // HasSentinel(-1): 0 («без звука») — валидное доменное значение, а не «не задано»; без этого EF при
        // вставке пользователя с явным 0 подставил бы DEFAULT 40. -1 вне домена 0..100 и в записи не попадает.
        users.Property(u => u.SoundVolume).HasColumnName("sound_volume").HasColumnType("smallint")
            .HasDefaultValue(SoundRules.DefaultVolume).HasSentinel(-1).IsRequired();
        users.Property(u => u.CreatedAt).HasColumnName("created_at").HasColumnType("datetime(6)").IsRequired();
        users.HasIndex(u => u.Login).IsUnique().HasDatabaseName("ux_users_login");

        var notes = modelBuilder.Entity<Note>();
        notes.ToTable("notes");
        notes.HasKey(n => n.Id);
        notes.Property(n => n.Id).HasColumnName("id");
        notes.Property(n => n.OwnerId).HasColumnName("owner_id").IsRequired();
        notes.Property(n => n.TicketNo).HasColumnName("ticket_no").IsRequired();
        notes.Property(n => n.Text).HasColumnName("text").HasColumnType("text").IsRequired();
        notes.Property(n => n.Tag).HasColumnName("tag").HasMaxLength(64).IsRequired();
        notes.Property(n => n.Status).HasColumnName("status").HasColumnType(StatusColumnType).IsRequired();
        notes.Property(n => n.RemindAt).HasColumnName("remind_at").HasColumnType("datetime(6)");
        notes.Property(n => n.CbState).HasColumnName("cb_state").HasColumnType(CbStateColumnType).IsRequired();
        notes.Property(n => n.CreatedAt).HasColumnName("created_at").HasColumnType("datetime(6)").IsRequired();
        notes.Property(n => n.UpdatedAt).HasColumnName("updated_at").HasColumnType("datetime(6)").IsRequired();
        notes.HasOne<User>().WithMany(u => u.Notes).HasForeignKey(n => n.OwnerId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_notes_owner");
        notes.HasIndex(n => new { n.OwnerId, n.TicketNo }).IsUnique().HasDatabaseName("ux_notes_owner_ticket");
        notes.HasIndex(n => new { n.OwnerId, n.Status }).HasDatabaseName("ix_notes_owner_status");
        notes.HasIndex(n => new { n.OwnerId, n.RemindAt }).HasDatabaseName("ix_notes_owner_remind");

        var tags = modelBuilder.Entity<UserTag>();
        tags.ToTable("user_tags");
        tags.HasKey(t => t.Id);
        tags.Property(t => t.Id).HasColumnName("id");
        tags.Property(t => t.OwnerId).HasColumnName("owner_id").IsRequired();
        tags.Property(t => t.Name).HasColumnName("name").HasMaxLength(32).IsRequired();
        tags.Property(t => t.Color).HasColumnName("color").HasColumnType("char(7)").IsFixedLength().HasMaxLength(7).IsRequired();
        tags.Property(t => t.CreatedAt).HasColumnName("created_at").HasColumnType("datetime(6)").IsRequired();
        tags.HasOne<User>().WithMany(u => u.Tags).HasForeignKey(t => t.OwnerId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_user_tags_owner");
        tags.HasIndex(t => new { t.OwnerId, t.Name }).IsUnique().HasDatabaseName("ux_user_tags_owner_name");

        var tokens = modelBuilder.Entity<RefreshToken>();
        tokens.ToTable("refresh_tokens");
        tokens.HasKey(t => t.Id);
        tokens.Property(t => t.Id).HasColumnName("id");
        tokens.Property(t => t.UserId).HasColumnName("user_id").IsRequired();
        tokens.Property(t => t.TokenHash).HasColumnName("token_hash").HasMaxLength(64).IsRequired();
        tokens.Property(t => t.ExpiresAt).HasColumnName("expires_at").HasColumnType("datetime(6)").IsRequired();
        tokens.Property(t => t.CreatedAt).HasColumnName("created_at").HasColumnType("datetime(6)").IsRequired();
        tokens.Property(t => t.RevokedAt).HasColumnName("revoked_at").HasColumnType("datetime(6)");
        tokens.HasOne(t => t.User).WithMany(u => u.RefreshTokens).HasForeignKey(t => t.UserId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("fk_refresh_tokens_user");
        tokens.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("ux_refresh_tokens_hash");
        tokens.HasIndex(t => t.UserId).HasDatabaseName("ix_refresh_tokens_user");
    }
}
