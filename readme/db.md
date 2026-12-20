# База данных — MySQL

Хранилище ShiftNote: MySQL 8.4 (проверено на 8.4.9), `utf8mb4` / `utf8mb4_0900_ai_ci`.
Схема v0.5 задаётся EF-миграциями (`api\ShiftNote.Api\Migrations`): `InitialCreate` → `ContractV02` → `ContractV03` → `ContractV04` → `ContractV05Admin`.
`db\schema.sql` отражает v0.5 (включая `users.lunch_start`/`lunch_end` из `ContractV03`, `users.sound_volume` из `ContractV04` и `users.role` из `ContractV05Admin`; сид администратора в `schema.sql` не входит — его делает только миграция); актуальная схема — миграции (см. ниже).

## Схема v0.5

| Таблица | Колонки | Индексы и связи |
|---|---|---|
| `users` | `id INT AI PK`, `login VARCHAR(64)`, `password_hash VARCHAR(255)`, `name VARCHAR(128)`, `role VARCHAR(16) NOT NULL DEFAULT 'operator'`, `next_ticket_no INT NOT NULL DEFAULT 1`, `lunch_start TIME NULL`, `lunch_end TIME NULL`, `sound_volume SMALLINT NOT NULL DEFAULT 40`, `created_at DATETIME(6)` | `ux_users_login (login)` UNIQUE |
| `notes` | `id INT AI PK`, `owner_id INT`, `ticket_no INT`, `text TEXT`, `tag VARCHAR(64)`, `status ENUM('open','done')`, `remind_at DATETIME(6) NULL`, `cb_state ENUM('none','pending','done','missed')`, `created_at DATETIME(6)`, `updated_at DATETIME(6)` | `ux_notes_owner_ticket (owner_id, ticket_no)` UNIQUE; `ix_notes_owner_status (owner_id, status)`; `ix_notes_owner_remind (owner_id, remind_at)`; FK `fk_notes_owner → users(id) ON DELETE CASCADE` |
| `user_tags` | `id INT AI PK`, `owner_id INT`, `name VARCHAR(32)`, `color CHAR(7)`, `created_at DATETIME(6)` | `ux_user_tags_owner_name (owner_id, name)` UNIQUE; FK `fk_user_tags_owner → users(id) ON DELETE CASCADE` |
| `refresh_tokens` | `id BIGINT AI PK`, `user_id INT`, `token_hash VARCHAR(64)`, `expires_at DATETIME(6)`, `created_at DATETIME(6)`, `revoked_at DATETIME(6) NULL` | `ux_refresh_tokens_hash (token_hash)` UNIQUE; `ix_refresh_tokens_user (user_id)`; FK `fk_refresh_tokens_user → users(id) ON DELETE CASCADE` |
| `__EFMigrationsHistory` | `MigrationId`, `ProductVersion` | служебная таблица EF Core |

Инварианты:
- у каждого владельца своя нумерация заявок 1, 2, 3…; номер выдаёт сервер из `users.next_ticket_no` (атомарный инкремент в транзакции), удаление заметок номера не переиспользует; у владельца без заметок `next_ticket_no = 1`;
- системные теги (`avaria`, `oplata`, `nastroika`, `zhaloba`, `drugoe`) в БД не хранятся — это константы API; в `notes.tag` для системного тега пишется ключ, для своего — название из `user_tags`;
- поля абонента (`phone`, `subscriber_name`) в схеме v0.2 отсутствуют и остались только в исторической миграции `InitialCreate`;
- личный обед оператора (v0.3): `users.lunch_start`, `users.lunch_end` — `TIME NULL` в локальном времени оператора; оба `NULL` — обед не учитывается; `lunch_start < lunch_end`. В v0.3 миграция `ContractV03` проставляла `14:00:00–15:00:00` существующим, но с v0.5 саморегистрация обед **не задаёт** (оба `NULL` — клиент спрашивает его при старте); существующие пользователи сохраняют своё значение.
- громкость звука уведомлений (v0.3): `users.sound_volume SMALLINT NOT NULL DEFAULT 40` — целое `0..100` (`100` — полный уровень встроенного сигнала, `0` — без звука); дефолт `40` получают новые пользователи при регистрации (`AuthService.RegisterAsync` + `DEFAULT` колонки) и существующие при миграции `ContractV04`.
- роль пользователя (v0.5): `users.role VARCHAR(16) NOT NULL DEFAULT 'operator'` — только `operator` или `admin` (константы `UserRoles` в API); саморегистрация всегда пишет `operator`; существующие строки при `ContractV05Admin` получают `operator` через `DEFAULT`; встроенный администратор — строка `login='admin'`, `name='Администратор'`, `role='admin'`, `password_hash` = bcrypt стартового пароля `admin` (work factor 12), `sound_volume=40`, `next_ticket_no=1`, `lunch_start/lunch_end=NULL`; сид идемпотентен (`INSERT … WHERE NOT EXISTS (login='admin')`) и живёт только в миграции, в `db\schema.sql` его нет.

## Миграции

| Миграция | Что делает |
|---|---|
| `20261218163151_InitialCreate` | создаёт `users`, `notes` (v0.1: `ticket_no VARCHAR(32)`, `phone`, `subscriber_name`, `tag ENUM`), `refresh_tokens` |
| `20261219042603_ContractV02` | добавляет `users.next_ticket_no`; перенумеровывает `notes.ticket_no` в 1..N по владельцам в порядке `created_at, id` (`ROW_NUMBER() OVER (PARTITION BY owner_id ORDER BY created_at, id)`); ставит `next_ticket_no = MAX(ticket_no) + 1` (у владельцев без заметок остаётся 1); удаляет `notes.phone`, `notes.subscriber_name`; меняет `ticket_no VARCHAR(32) → INT NOT NULL` и `tag ENUM → VARCHAR(64)`; создаёт `user_tags`; создаёт уникальные индексы `ux_notes_owner_ticket` и `ux_user_tags_owner_name` |
| `20261219050429_ContractV03` | волна v0.3 «Обед»: добавляет `users.lunch_start TIME NULL`, `users.lunch_end TIME NULL`; всем существующим пользователям проставляет `lunch_start = '14:00:00'`, `lunch_end = '15:00:00'`. `Down` удаляет обе колонки (значения обеда теряются) |
| `20261219052013_ContractV04` | волна v0.3: добавляет `users.sound_volume SMALLINT NOT NULL DEFAULT 40` (громкость звука уведомлений `0..100`); существующие строки получают `40` через `DEFAULT` (`ALTER TABLE users ADD sound_volume smallint NOT NULL DEFAULT 40`). `Down` удаляет колонку (значения громкости теряются) |
| `20261220084500_ContractV05Admin` | волна v0.5: добавляет `users.role VARCHAR(16) NOT NULL DEFAULT 'operator'` (существующие строки получают `operator` через `DEFAULT`) и идемпотентно создаёт встроенного администратора `admin` (`name='Администратор'`, `role='admin'`, `password_hash` = bcrypt стартового пароля `admin`, `created_at = UTC_TIMESTAMP(6)`): `INSERT INTO users (login, password_hash, name, role, created_at) SELECT … FROM DUAL WHERE NOT EXISTS (SELECT 1 FROM users WHERE login='admin')` — если логин `admin` уже занят, сид пропускается без ошибки. `Down` удаляет сид-строку (`login='admin' AND role='admin'`, её зависимости — каскадом) и колонку `role` (роли всех пользователей теряются) |

Приложение миграции при старте не запускает: `Program.cs` только валидирует конфигурацию. Миграции применяются командой EF Core с той же строкой подключения, что и у приложения (строка подключения и `Jwt:Key` берутся из user-secrets/переменных окружения и в репозиторий не попадают):

```powershell
# переменные окружения для процесса (значения не коммитить)
$env:ConnectionStrings__Default = '<строка подключения MySQL>'
$env:Jwt__Key = '<ключ не короче 32 байт>'
dotnet ef database update --project api\ShiftNote.Api --startup-project api\ShiftNote.Api
```

Точечно до/после конкретной миграции: `dotnet ef database update <MigrationId> --project api\ShiftNote.Api --startup-project api\ShiftNote.Api` (например, `20261218163151_InitialCreate` — только v0.1).

## Обновление существующей БД (v0.1 → v0.3)

1. **Резервная копия.** `mysqldump --single-transaction --routines --triggers --databases shiftnote > shiftnote-backup-YYYYMMDD.sql` (или штатный скрипт резервного копирования). Без копии не начинать: `ContractV02` безвозвратно удаляет `notes.phone` и `notes.subscriber_name`.
2. **Прогон на копии.** Восстановить дамп в отдельную БД (например, `shiftnote_upgrade_test`), применить `dotnet ef database update` к копии и сверить результат запросами из п. 4.
3. **Применение к рабочей БД.** Остановить `ShiftNote.Api`, применить `dotnet ef database update` к `shiftnote`, запустить API.
4. **Проверка после миграции.**
   - `SELECT * FROM __EFMigrationsHistory;` — все пять миграций подряд: `InitialCreate`, `ContractV02`, `ContractV03`, `ContractV04`, `ContractV05Admin` (при обновлении только до v0.2 — первые две, до v0.3 — четыре);
   - `SELECT owner_id, MIN(ticket_no), MAX(ticket_no), COUNT(*) FROM notes GROUP BY owner_id;` — номера идут 1..N без дыр;
   - `SELECT id, login, next_ticket_no FROM users;` — `next_ticket_no = MAX(ticket_no) + 1`, у владельцев без заметок `1`;
   - `SHOW CREATE TABLE notes;` — `ticket_no int NOT NULL`, `tag varchar(64)`, нет `phone`/`subscriber_name`, есть `ux_notes_owner_ticket`;
   - `SHOW CREATE TABLE user_tags;` — есть `ux_user_tags_owner_name`;
   - `SELECT COUNT(*) FROM notes WHERE tag NOT IN ('avaria','oplata','nastroika','zhaloba','drugoe');` — 0;
   - `SHOW COLUMNS FROM users LIKE 'lunch%';` — `lunch_start time YES NULL`, `lunch_end time YES NULL` (после `ContractV03`);
   - `SELECT id, login, lunch_start, lunch_end FROM users;` — у существующих операторов после `ContractV03` `14:00:00`–`15:00:00`.
   - `SHOW COLUMNS FROM users LIKE 'sound%';` — `sound_volume smallint NO 40` (после `ContractV04`);
   - `SELECT id, login, sound_volume FROM users;` — у существующих операторов после `ContractV04` `40` (кроме уже изменивших громкость через `PUT /api/me/sound`);
   - `SHOW COLUMNS FROM users LIKE 'role';` — `role varchar(16) NO operator` (после `ContractV05Admin`);
   - `SELECT id, login, role, name, LEFT(password_hash, 7) AS hash_prefix FROM users WHERE login = 'admin';` — одна строка: `login=admin`, `role=admin`, `name=Администратор`, `hash_prefix=$2a$12$`. Если до миграции в БД уже была строка с `login='admin'` (её мог занять обычный пользователь саморегистрацией), сид идемпотентно пропускается (`WHERE NOT EXISTS`) и встроенного админа не появится — такую строку нужно разобрать вручную (переименовать логин или назначить `role='admin'`).

Откат (`Down` миграции `ContractV02`, `dotnet ef database update 20261218163151_InitialCreate`) исполняется, но **необратим**: `user_tags` удаляется (свои теги теряются), не-системные значения `notes.tag` заменяются на `drugoe`, `ticket_no` возвращается к `VARCHAR(32)` с уже перенумерованными значениями, `phone`/`subscriber_name` восстанавливаются пустыми строками. Основной путь восстановления — резервная копия из п. 1.

### Обновление v0.2 → v0.3 (`ContractV03`)

Данные не удаляются: добавляются две nullable-колонки `users.lunch_start`/`lunch_end`, всем существующим операторам проставляется обед `14:00–15:00` (значения `notes` не меняются). Применяется той же командой `dotnet ef database update` (после `ContractV02`). Откат (`dotnet ef database update 20261219042603_ContractV02`) удаляет обе колонки — выставленные операторами значения обеда теряются, `Down` для этой миграции безвозвратен.

### Обновление `ContractV03` → `ContractV04` (громкость звука)

Данные не удаляются: добавляется `users.sound_volume SMALLINT NOT NULL DEFAULT 40`; существующие строки получают `40` через `DEFAULT` (значения обеда и `notes` не меняются). Применяется той же командой `dotnet ef database update` (после `ContractV03`). Откат (`dotnet ef database update 20261219050429_ContractV03`) удаляет колонку — выставленные операторами значения громкости теряются; повторный upgrade снова проставляет всем `40`.

### Обновление `ContractV04` → `ContractV05Admin` (админка пользователей)

Данные не удаляются: добавляется `users.role VARCHAR(16) NOT NULL DEFAULT 'operator'` (существующие строки получают `operator` через `DEFAULT`; `notes`, обед и громкость не меняются) и идемпотентно создаётся встроенный администратор `admin`/`admin` (`role='admin'`, `name='Администратор'`, `password_hash` — bcrypt work factor 12, `created_at = UTC_TIMESTAMP(6)`, остальные поля по умолчанию: `sound_volume=40`, `next_ticket_no=1`, `lunch_start/lunch_end=NULL`). Применяется той же командой `dotnet ef database update` (после `ContractV04`). Стартовый пароль `admin` следует сменить через `PUT /api/admin/users/{id}` (`newPassword`). Откат (`dotnet ef database update 20261219052013_ContractV04`) удаляет сид-строку `login='admin' AND role='admin'` (вместе с её заметками/тегами/токенами каскадом) и колонку `role` — роли всех пользователей теряются; повторный upgrade снова проставляет всем `operator` и пересоздаёт `admin`/`admin`, если логин `admin` свободен.

## Тестовая БД

- Интеграционные тесты (`tests\api\Integration\*`) работают только с БД, в имени которой есть `test` (проверка в `MySqlIntegrationTests`/`MySqlTestHost`): по умолчанию `shiftnote_test`. Рабочую `shiftnote` тесты не трогают.
- Включение: переменная окружения `SHIFTNOTE_TEST_CONNECTION` со строкой подключения к тестовой БД (создать БД заранее; пользователю нужны права на неё). Тесты сами вызывают `MigrateAsync` (с нуля или добивают недостающие миграции) и создают уникальные логины, поэтому повторные прогоны безопасны.
- Без переменной все интеграционные тесты помечаются `SKIP` (это не `passed`).
- Пример (значения не коммитить):
  ```powershell
  $env:SHIFTNOTE_TEST_CONNECTION = 'Server=127.0.0.1;Port=3306;Database=shiftnote_test;User=<test_user>;Password=<password>;'
  dotnet test tests\api\ShiftNote.Api.Tests.csproj
  ```
