# API — ShiftNote.Api

Backend ShiftNote на ASP.NET Core Web API (`net8.0`): аутентификация, заметки по звонкам, теги, личный обед оператора, громкость звука уведомлений, перезвоны, фильтры и поиск, админка пользователей (роль `admin`). DTO и контракты — в `ShiftNote.Shared` (`api\ShiftNote.Shared\Contracts.cs`).

- solution: `api\ShiftNote.sln` (`ShiftNote.Api`, `ShiftNote.Shared`)
- запуск: `dotnet run --project api\ShiftNote.Api` (адрес из `Properties\launchSettings.json`, по умолчанию `http://localhost:5285`)
- проверка: `GET /health` → `200`, `{"status":"ok"}` (без БД и без токена)

Всего 22 эндпоинта: 1 служебный + 21 под `/api`.

## Конфигурация

Задаётся через user-secrets или переменные окружения (`Jwt__Key`, `ConnectionStrings__Default`). В `appsettings.json` секретов нет.

| Ключ | Обязателен | Правило |
|---|---|---|
| `Jwt:Key` | да | не короче 32 байт UTF-8 |
| `Jwt:Issuer` | нет | по умолчанию `ShiftNote` |
| `Jwt:Audience` | нет | по умолчанию `ShiftNote.Client` |
| `Jwt:AccessTokenMinutes` | нет | 1..1440, по умолчанию 15 |
| `Jwt:RefreshTokenDays` | нет | 1..365, по умолчанию 14 |
| `ConnectionStrings:Default` | да | корректная строка MySQL, обязательны `Server` и `Database` |

Fail-fast (`Program.cs` → `StartupConfiguration.Validate`): без валидных `Jwt:Key` и `ConnectionStrings:Default` приложение не стартует (`InvalidOperationException`), значения секретов в текст ошибки не попадают.

## Ошибки

Все ошибки — `application/problem+json` (`Infrastructure/ErrorHandlingMiddleware.cs`, `Problems.cs`):

- `400` — валидация: `HttpValidationProblemDetails` с полем `errors` (`поле → [сообщения]`), title «Ошибка валидации»;
- `400` — битый JSON / тело не того формата: title «Некорректный запрос», detail «Тело запроса не соответствует ожидаемому формату», без поля `errors` (включено `RouteHandlerOptions.ThrowOnBadRequest`);
- `415` — не-JSON `Content-Type`: title «Неподдерживаемый тип содержимого», detail «Ожидается Content-Type: application/json.». Два варианта: `SoundEndpoints` и `ScheduleEndpoints` читают тело вручную и отдают такой 415 сами — только при непустом теле (пустое тело с `text/plain` → `400` на `errors.body`, см. «Обед» и «Звук»); для остальных JSON-эндпоинтов (notes/tags/admin) `Content-Type` проверяет биндинг Minimal API до чтения тела, поэтому 415 приходит по самому `Content-Type`, даже при пустом теле (стандартный ответ Minimal API 415 с пустым телом `ErrorHandlingMiddleware` переписывает в `problem+json`);
- `415`-правило несимметрично по `text/json`: `schedule`/`sound` принимают только `application/json` и `application/*+json` (`text/json` → `415`), а `notes`/`tags`/`admin` через биндинг Minimal API принимают и `text/json`;
- `401` — нет/просрочен/невалиден JWT или нет валидного `sub`: title «Требуется авторизация»;
- `403` — «Доступ запрещён» (аутентифицированный пользователь без нужной роли, например не-админ в `/api/admin/users`); формат `problem+json` задают события `JwtBearer` (`OnChallenge`/`OnForbidden` в `JwtTokenService.ConfigureBearer`);
- `404` — «Ресурс не найден» / «Заметка не найдена» (в т.ч. чужая заметка) / «Пользователь не найден.» (админка);
- `409` — «Конфликт» (занятый логин, занятый номер заявки, удаление собственной учётной записи в админке);
- `500` — «Внутренняя ошибка сервера», detail без внутренних деталей.

## Эндпоинты

### Служебный

- `GET /health` — `200 {"status":"ok"}`.

### Auth — `/api/auth` (анонимные, кроме logout)

| Метод | Путь | Тело | Ответ |
|---|---|---|---|
| POST | `/register` | `RegisterRequest` | `201 AuthResponse`, `409` если логин занят |
| POST | `/login` | `LoginRequest` | `200 AuthResponse`, `401` при неверных данных |
| POST | `/refresh` | `RefreshRequest` | `200 AuthResponse`, `401` при невалидном/отозванном/истёкшем токене |
| POST | `/logout` | `RefreshRequest` | `204`, отзывает refresh-токен |

Правила:
- логин: 3..64 символа, буквы/цифры/`.`/`-`/`_`, хранится в нижнем регистре;
- пароль: не короче 8 символов и не длиннее 72 байт UTF-8; хранится bcrypt (work factor 12);
- имя: 1..128 символов после trim;
- роль: саморегистрация всегда создаёт `operator` (`users.role`); роль из тела запроса не берётся (лишнее поле игнорируется); `admin` назначается только администратором через `/api/admin/users` или сидом миграции `ContractV05Admin`;
- личный обед при регистрации **не задаётся** (волна v0.5): `users.lunch_start` / `lunch_end` остаются `NULL`, `GET /api/me/schedule` → `{"lunchStart":null,"lunchEnd":null}`; клиент спрашивает обед при старте. Существующим пользователям обед `14:00–15:00` проставила миграция `ContractV03`;
- новому пользователю при регистрации ставится громкость звука уведомлений `40` (`users.sound_volume`, см. «Звук уведомлений»);
- access-токен — JWT HS256, claims `sub` (id владельца), `unique_name` (логин), `name`, `role` (`operator` | `admin`); `MapInboundClaims = false`, `ClockSkew = 5s`, `RoleClaimType = "role"`;
- в ответах auth (`AuthResponse.User`, `UserDto`) возвращается роль `role`; политика авторизации `"Admin"` требует claim `role=admin`;
- refresh-токен случайный, в БД хранится только его SHA-256-хэш; при `refresh` старый токен отзывается и выдаётся новая пара; повторное предъявление отозванного токена или гонка двух refresh гасят все активные refresh-токены пользователя (`401`).

### Notes — `/api/notes` (требуется `Authorization: Bearer <access>`)

Все операции только над своими заметками (`owner_id` из claim `sub`); чужая заметка = `404`.

| Метод | Путь | Тело | Ответ |
|---|---|---|---|
| GET | `/api/notes?status=&tag=&q=&sort=` | — | `200 NoteDto[]` |
| POST | `/api/notes` | `NoteWriteRequest` | `201 NoteDto` + `Location: /api/notes/{id}` |
| GET | `/api/notes/{id}` | — | `200 NoteDto` |
| PUT | `/api/notes/{id}` | `NoteWriteRequest` | `200 NoteDto` |
| DELETE | `/api/notes/{id}` | — | `204` |
| PATCH | `/api/notes/{id}/reminder` | `ReminderRequest` | `200 NoteDto` |
| PATCH | `/api/notes/{id}/status` | `NoteStatusRequest` | `200 NoteDto` |

Параметры списка:
- `status`: `open` | `done` | `overdue` (`overdue` = `cb_state = pending` и `remind_at < now`);
- `tag`: тег, до 64 символов, точное совпадение;
- `q`: до 100 символов; поиск по номеру заявки (подстрока) и тексту (без учёта регистра);
- `sort`: `new` (по умолчанию: `created_at` desc, `id` desc) | `old` (`created_at` asc, `id` asc) | `remind` (сначала с `remind_at`, затем по `remind_at` asc, `id` desc).

### Tags — `/api/tags` (требуется Bearer)

| Метод | Путь | Тело | Ответ |
|---|---|---|---|
| GET | `/api/tags` | — | `200 TagDto[]`: сначала 5 системных (`IsSystem=true`), затем свои теги владельца (`IsSystem=false`) |
| POST | `/api/tags` | `TagCreateRequest` | `201 TagDto` + `Location: /api/tags` (отдельного маршрута `GET /api/tags/{key}` нет, `Location` указывает на список тегов владельца), `400` при ошибке валидации |

### Обед (расписание) — `/api/me/schedule` (требуется Bearer)

Личный обед оператора (волна v0.3, контракт — `docs\operator-day.md`). Владелец берётся только из JWT (`sub`), id в запросе не передаётся — свой обед доступен только своему оператору.

| Метод | Путь | Тело | Ответ |
|---|---|---|---|
| GET | `/api/me/schedule` | — | `200 ScheduleDto`: `LunchStart`, `LunchEnd` — `"HH:mm"` или оба `null` |
| PUT | `/api/me/schedule` | `ScheduleWriteRequest` | `200 ScheduleDto` сохранённого значения (канонический `"HH:mm"` или оба `null`) |

Правила:
- `LunchStart`/`LunchEnd` — строка строго `"HH:mm"` (`00:00`–`23:59`, часы и минуты из двух цифр) или `null`; пробелы по краям обрезаются; пустая/пробельная строка = `null`;
- оба поля пустые (`null`) — обед выключен: `200 ScheduleDto(null, null)`, в БД оба `NULL`;
- задано только одно поле — `400` на ключ пустого поля: `errors.lunchEnd` (задано только начало) или `errors.lunchStart` (задан только конец) — «Укажите и начало, и конец обеда или оставьте оба поля пустыми.»;
- неверный формат — `400` на ключ поля: `errors.lunchStart` / `errors.lunchEnd`;
- `lunchStart < lunchEnd` по минутам, иначе `400` на `errors.lunchEnd`; равные границы и обед через полночь (`23:59`–`00:00`) запрещены;
- пустое тело (при любом `Content-Type`) и тело `null` — `400` на `errors.body` (тело читается вручную в `ScheduleEndpoints`, как в `SoundEndpoints`);
- битый JSON и тело не того типа (например, число вместо строки: `{"lunchStart":1400,…}`) — `400` «Некорректный запрос» (title, без `errors`); не-ASCII цифры (`"١٤:٠٠"`) — `400` на `errors.lunchStart`;
- не-JSON `Content-Type` при непустом теле (`text/plain`) — `415` `problem+json` «Неподдерживаемый тип содержимого» (пустое тело с `text/plain` — `400` на `errors.body`, не `415`);
- лишние поля тела (`userId`, `ownerId`, `id`) игнорируются — владелец всегда из JWT (`sub`);
- обед хранится на сервере в `users.lunch_start` / `users.lunch_end` (`TIME NULL`, локальное время оператора); ответ — канонический `"HH:mm"`.

### Звук уведомлений — `/api/me/sound` (требуется Bearer)

Личная громкость звука уведомлений оператора (волна v0.3). Владелец берётся только из JWT (`sub`), id в запросе не передаётся (лишние поля тела игнорируются).

| Метод | Путь | Тело | Ответ |
|---|---|---|---|
| GET | `/api/me/sound` | — | `200 SoundSettingsDto`: `{ "soundVolume": 40 }` |
| PUT | `/api/me/sound` | `SoundSettingsWriteRequest`: `{ "soundVolume": 73 }` | `200 SoundSettingsDto` сохранённого значения |

Правила:
- `soundVolume` — обязательное целое число `0..100`: `100` — полный уровень встроенного сигнала, `0` — без звука; значение по умолчанию `40` (новым пользователям при регистрации и существующим при миграции `ContractV04`);
- поле `soundVolume` отсутствует или `null` — `400` на `errors.soundVolume`;
- значение вне `0..100` (например, `-1`, `101`) — `400` на `errors.soundVolume`;
- пустое тело, литерал `null`, битый JSON, неверный тип поля (число строкой `"5"`, булево, строка, массив вместо числа; числа читаются строго, `NumberHandling.Strict`; дробные `5.0`/`5.5`/`1e2` не усекаются) — `400` на `errors.body` (тело читается вручную в `SoundEndpoints`, чтобы все эти случаи давали `errors.body`, а не общий «Некорректный запрос»);
- не-JSON `Content-Type` при непустом теле (например, `text/plain`) — `415` `problem+json` «Неподдерживаемый тип содержимого»; пустое тело при любом `Content-Type` — `400` на `errors.body`;
- громкость хранится на сервере в `users.sound_volume` (`SMALLINT NOT NULL DEFAULT 40`); ответ — фактически сохранённое значение (при чтении из БД ограничивается `0..100`).

### Админка пользователей — `/api/admin/users` (требуется Bearer, роль `admin`)

Волна v0.5. Вся группа закрыта политикой `"Admin"` (`RequireAuthorization("Admin")` → claim `role = admin` в access-токене): аноним получает `401 problem+json`, аутентифицированный не-админ (роль `operator`) — `403 problem+json` «Доступ запрещён».

> Сид встроенного администратора: логин `admin`, пароль `admin` (bcrypt, work factor 12), имя «Администратор», роль `admin`; создаётся миграцией `ContractV05Admin` (идемпотентно). Пароль стартовый — его следует сменить через `PUT /api/admin/users/{id}` (`newPassword`).

| Метод | Путь | Тело | Ответ |
|---|---|---|---|
| GET | `/api/admin/users` | — | `200 AdminUserDto[]`, порядок по `Id`; `NotesCount` — число заметок владельца |
| POST | `/api/admin/users` | `AdminUserCreateRequest` | `201 AdminUserDto` + `Location: /api/admin/users`, `409` если логин занят |
| PUT | `/api/admin/users/{id}` | `AdminUserUpdateRequest` | `200 AdminUserDto`, `404` если пользователя нет, `409` если логин занят другим |
| DELETE | `/api/admin/users/{id}` | — | `204` (удаляются заметки, свои теги и refresh-токены пользователя), `404` если пользователя нет, `409` при попытке удалить себя |

Поля `AdminUserDto`: `Id`, `Login`, `Name`, `Role`, `LunchStart`, `LunchEnd` (канонический `"HH:mm"` или оба `null`), `SoundVolume`, `CreatedAt`, `NotesCount`.

Правила создания (`POST`):
- `login`: 3..64 символа, буквы/цифры/`.`/`-`/`_`; нормализуется (trim + нижний регистр); дубликат (в т.ч. в другом регистре) → `409` «Логин уже занят.»;
- `name`: 1..128 символов после trim;
- `password`: 4..72 байта UTF-8 (для админ-создаваемых аккаунтов минимум 4 символа, не 8; максимум — 72 байта, лимит bcrypt), хранится bcrypt (work factor 12);
- `role`: `null`/пусто → `operator`; иначе только `operator` | `admin` (строго в нижнем регистре), иное → `400` на `errors.role`;
- `lunchStart`/`lunchEnd`: правила как у `PUT /api/me/schedule` (оба `null` — обед выключен; оба заданы — `"HH:mm"` и `lunchStart < lunchEnd`; половинчатое состояние/формат/порядок → `400` на `errors.lunchStart`/`errors.lunchEnd`);
- дефолты нового пользователя: `SoundVolume = 40`, `NextTicketNo = 1`, `CreatedAt = now` (UTC).

Правила обновления (`PUT`, полное обновление):
- `login`, `name`, `role` обязательны и валидируются теми же правилами (`role` — только `operator` | `admin`); `lunchStart`/`lunchEnd` — как выше, оба `null` очищают обед;
- `newPassword`: `null`/пустая (пробельная) строка — пароль не меняется; иначе 4..72 байта UTF-8 → новый bcrypt-хеш, и **все активные refresh-токены пользователя отзываются** (`revoked_at = now`; старые сессии перестают обновляться, вход — по новому паролю). Без смены пароля сессии не отзываются;
- самозащита: нельзя изменить роль собственной учётной записи (`id` из claim `sub` == `{id}` и новая роль отличается от текущей) → `400` `errors.role` = «Нельзя изменить роль собственной учётной записи.»; полное обновление своей записи с той же ролью разрешено;
- нет пользователя → `404` «Пользователь не найден.»; дубликат логина другого пользователя → `409` «Логин уже занят.».

Правила удаления (`DELETE`):
- себя удалить нельзя (`id` == `sub`) → `409` «Нельзя удалить собственную учётную запись.»;
- пользователь удаляется явно в транзакции вместе с зависимостями: его заметки (`notes`), свои теги (`user_tags`) и refresh-токены (`refresh_tokens`);
- нет пользователя → `404` «Пользователь не найден.».

Тело `POST`/`PUT` читается стандартным биндингом Minimal API (как notes/tags): пустое тело/невалидный JSON → `400` «Некорректный запрос», не-JSON `Content-Type` → `415 problem+json`. Ошибки валидации — `400` с `errors` по именам полей (`login`, `name`, `password`, `role`, `lunchStart`, `lunchEnd`, `newPassword`).

### Reminder — `PATCH /api/notes/{id}/reminder`

`ReminderRequest.Action`: `set` | `snooze` | `done` | `missed`.
- `set` — нужен `RemindAt` в будущем, ставит `remind_at` и `cb_state = pending`;
- `snooze` — `remind_at = now + 5 минут` (с точностью до целой секунды, миллисекунды отбрасываются), `cb_state = pending` (отсчёт от текущего момента);
- `done` — `cb_state = done`, `missed` — `cb_state = missed` (для них нужен активный перезвон: `pending` + `remind_at`);
- для решённой заметки (`status = done`) перезвон недоступен (`400`).

## DTO (`ShiftNote.Shared`)

```csharp
RegisterRequest(string Login, string Password, string Name)
LoginRequest(string Login, string Password)
RefreshRequest(string RefreshToken)
UserDto(int Id, string Login, string Name, string Role = "operator")
AuthResponse(UserDto User, string AccessToken, string RefreshToken, DateTimeOffset ExpiresAt)

AdminUserDto(int Id, string Login, string Name, string Role, string? LunchStart, string? LunchEnd,
             int SoundVolume, DateTimeOffset CreatedAt, int NotesCount)
AdminUserCreateRequest(string Login, string Password, string Name, string? Role = null,
                       string? LunchStart = null, string? LunchEnd = null)
AdminUserUpdateRequest(string Login, string Name, string Role, string? LunchStart, string? LunchEnd,
                       string? NewPassword = null)

NotesQuery(string? Status = null, string? Tag = null, string? Q = null, string? Sort = null)
NoteWriteRequest(string Text, string Tag, DateTimeOffset? RemindAt)
NoteStatusRequest(string Status)
ReminderRequest(string Action, DateTimeOffset? RemindAt = null)
TagDto(string Key, string Label, string Color, bool IsSystem)
TagCreateRequest(string Label, string? Color = null)
NoteDto(int Id, int TicketNo, string Text, string Tag, string Status,
        DateTimeOffset? RemindAt, string CbState, DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt, bool IsOverdue)
ScheduleDto(string? LunchStart, string? LunchEnd)
ScheduleWriteRequest(string? LunchStart, string? LunchEnd)
SoundSettingsDto(int SoundVolume)
SoundSettingsWriteRequest(int? SoundVolume)
```

Поля абонента (имя, телефон) из контракта удалены. Все даты в ответах — UTC в формате ISO 8601.

## Правила v0.2

### Автонумерация заявок
- Номер `TicketNo` присваивает сервер; у каждого оператора своя нумерация 1, 2, 3… (`users.next_ticket_no`, старт 1).
- Создание идёт в транзакции: атомарный `UPDATE users SET next_ticket_no = next_ticket_no + 1`, затем вставка заметки с `ticket_no = next_ticket_no - 1`; уникальный индекс `ux_notes_owner_ticket (owner_id, ticket_no)`.
- Номера монотонны и не переиспользуются после удаления заметок; при гонке и дубликате — `409`.
- В запросе `POST`/`PUT` номера нет — он не редактируется.

### Заметка
- `Text` — обязателен, после trim 1..4000 символов;
- `Tag` — системный ключ (`avaria`, `oplata`, `nastroika`, `zhaloba`, `drugoe`) или название своего тега владельца (без учёта регистра); иначе `400`. Для системного в БД пишется ключ, для своего — название как создано;
- `RemindAt` — необязателен; новое время должно быть в будущем. При всех записях (`POST`/`PUT`, `set`, `snooze`) время нормализуется к целым секундам UTC (миллисекунды отбрасываются). При редактировании (PUT) уже установленное неизменённое время не проверяется по `now` (можно править просроченную заметку); «неизменённость» сравнивается с точностью до секунды, поэтому старые записи с миллисекундами не ломают сохранение. `null` снимает перезвон (`cb_state = none`). Решённой заметке перезвон не назначается;
- `Status` в `NoteWriteRequest` отсутствует: новая заметка всегда `open`, `PUT` статус не меняет;
- статус меняется только через `PATCH /api/notes/{id}/status`: `open` | `done`; `done` очищает `remind_at` и ставит `cb_state = none`;
- `IsOverdue` вычисляет сервер: `cb_state = pending` и `remind_at < now`.

### Теги
- Системные: `avaria` «Авария» `#F87171`, `oplata` «Оплата» `#FBBF24`, `nastroika` «Настройка» `#60A5FA`, `zhaloba` «Жалоба» `#E879F9`, `drugoe` «Другое» `#6E727C`;
- свои теги (`user_tags`): `label` после trim 1..32 символа; совпадение с системным ключом или названием (без учёта регистра) запрещено; дубликат названия у владельца запрещён (`400`, уникальный индекс `ux_user_tags_owner_name (owner_id, name)`);
- `color` — необязателен: `#RRGGBB` (нормализуется в верхний регистр) или цвет из палитры по числу уже созданных тегов;
- `TagDto.Key` для своего тега равен `Label`.

## БД и миграции

EF Core + Pomelo MySQL 8.4, миграции в `api\ShiftNote.Api\Migrations`:
- `20261218163151_InitialCreate` — `users`, `notes`, `refresh_tokens`;
- `20261219042603_ContractV02` — `users.next_ticket_no`, перенумерация существующих заметок 1..N у каждого владельца, удаление `phone` и `subscriber_name`, `notes.ticket_no` VARCHAR(32) → INT, `notes.tag` ENUM → VARCHAR(64), таблица `user_tags`, индексы `ux_notes_owner_ticket` и `ux_user_tags_owner_name`;
- `20261219050429_ContractV03` — `users.lunch_start` и `users.lunch_end` (`TIME NULL`, локальное время оператора); всем существующим пользователям проставляется обед `14:00–15:00`; `Down` удаляет обе колонки;
- `20261219052013_ContractV04` — `users.sound_volume` (`SMALLINT NOT NULL DEFAULT 40`, громкость звука уведомлений `0..100`); существующие строки получают `40` через `DEFAULT`; `Down` удаляет колонку;
- `20261220084500_ContractV05Admin` (волна v0.5) — `users.role` (`VARCHAR(16) NOT NULL DEFAULT 'operator'`; существующие строки становятся `operator`); идемпотентный сид администратора `admin`/`admin` (`role='admin'`, bcrypt work factor 12, вставка `INSERT … WHERE NOT EXISTS (login='admin')`); `Down` удаляет сид-админа (`login='admin' AND role='admin'`, зависимости — каскадом) и колонку `role`.

SQL-схема для Workbench — `db\schema.sql` (соответствует v0.5: колонка `users.role` из `ContractV05Admin`; сид администратора — только в миграции, в `schema.sql` его нет).
