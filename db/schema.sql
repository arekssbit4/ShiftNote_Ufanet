-- Схема БД ShiftNote (MySQL 8), контракт v0.5. Совпадает с моделью EF Core
-- (миграции InitialCreate + ContractV02 + ContractV03 + ContractV04 + ContractV05Admin).
-- Сид встроенного администратора (login='admin', role='admin') выполняется только миграцией
-- ContractV05Admin, в этом файле его нет.
-- Применение: mysql -u <user> -p < db/schema.sql
-- Для уже существующей БД — не этот файл, а `dotnet ef database update` (см. readme\db.md).

CREATE DATABASE IF NOT EXISTS shiftnote
  CHARACTER SET utf8mb4
  COLLATE utf8mb4_0900_ai_ci;

USE shiftnote;

CREATE TABLE IF NOT EXISTS users (
  id INT NOT NULL AUTO_INCREMENT,
  login VARCHAR(64) NOT NULL,
  password_hash VARCHAR(255) NOT NULL,
  name VARCHAR(128) NOT NULL,
  role VARCHAR(16) NOT NULL DEFAULT 'operator',
  next_ticket_no INT NOT NULL DEFAULT 1,
  lunch_start TIME NULL,
  lunch_end TIME NULL,
  sound_volume SMALLINT NOT NULL DEFAULT 40,
  created_at DATETIME(6) NOT NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_users_login (login)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS notes (
  id INT NOT NULL AUTO_INCREMENT,
  owner_id INT NOT NULL,
  ticket_no INT NOT NULL,
  text TEXT NOT NULL,
  tag VARCHAR(64) NOT NULL,
  status ENUM('open','done') NOT NULL,
  remind_at DATETIME(6) NULL,
  cb_state ENUM('none','pending','done','missed') NOT NULL,
  created_at DATETIME(6) NOT NULL,
  updated_at DATETIME(6) NOT NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_notes_owner_ticket (owner_id, ticket_no),
  KEY ix_notes_owner_status (owner_id, status),
  KEY ix_notes_owner_remind (owner_id, remind_at),
  CONSTRAINT fk_notes_owner FOREIGN KEY (owner_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS user_tags (
  id INT NOT NULL AUTO_INCREMENT,
  owner_id INT NOT NULL,
  name VARCHAR(32) NOT NULL,
  color CHAR(7) NOT NULL,
  created_at DATETIME(6) NOT NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_user_tags_owner_name (owner_id, name),
  CONSTRAINT fk_user_tags_owner FOREIGN KEY (owner_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS refresh_tokens (
  id BIGINT NOT NULL AUTO_INCREMENT,
  user_id INT NOT NULL,
  token_hash VARCHAR(64) NOT NULL,
  expires_at DATETIME(6) NOT NULL,
  created_at DATETIME(6) NOT NULL,
  revoked_at DATETIME(6) NULL,
  PRIMARY KEY (id),
  UNIQUE KEY ux_refresh_tokens_hash (token_hash),
  KEY ix_refresh_tokens_user (user_id),
  CONSTRAINT fk_refresh_tokens_user FOREIGN KEY (user_id) REFERENCES users (id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
