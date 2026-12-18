# Задача 00. Этап 0 — каркас API: ShiftNote.Api + ShiftNote.Shared

- Исполнитель: Core Developer
- Ветка: `feature/0-api-core` от свежего `main`
- Окружение: установлены .NET SDK 8.0.428 и 10.0.404, WebView2 Runtime есть, MySQL Server/Workbench на машине пока не найдены (для этапа 0 не нужны). Целься в `net8.0`.

## Цель
Создать собирающийся каркас backend-части в `D:\ShiftNote\api\`.

## Что сделать
- solution `api\ShiftNote.sln` с проектами:
  - `api\ShiftNote.Api` — ASP.NET Core Web API (`net8.0`);
  - `api\ShiftNote.Shared` — class library (`net8.0`) для общих DTO/контрактов, подключить к Api.
- один эндпоинт `GET /health` → 200, например `{"status":"ok"}`.
- в корне репозитория при необходимости дополнить `.gitignore` (bin, obj, .vs и т.п.).
- заглушки README компонентов в `readme\`: `api.md`, `client.md`, `db.md`, `tests.md` (пара строк: что за компонент).
- `bin\`, `obj\` в git не тащить; комментариев в коде почти нет; временных файлов не оставлять.

## Критерий готовности
- `dotnet build api\ShiftNote.sln` — без ошибок;
- запуск API и запрос `GET /health` возвращают 200 (вывод приложить в «Результат»).

## Результат

- Сделано:
  - `api\ShiftNote.sln` (обычный `.sln`) с проектами `ShiftNote.Api` (ASP.NET Core Web API, `net8.0`) и `ShiftNote.Shared` (classlib, `net8.0`); `ShiftNote.Api` ссылается на `ShiftNote.Shared`.
  - `Program.cs` минимальный: `GET /health` → `200`, тело `{"status":"ok"}`. Адрес из `Properties\launchSettings.json` — `http://localhost:5285`, браузер при старте не открывается. Шаблонный `weatherforecast` и пакеты Swagger/OpenAPI убраны.
  - `ShiftNote.Api.http` переведён на `/health`. Шаблонный `appsettings.Development.json` удалён (он в `.gitignore`, в репозиторий не попал).
  - Заглушки README компонентов: `readme\api.md`, `readme\client.md`, `readme\db.md`, `readme\tests.md`. Пустые `.gitkeep` из `api\` и `readme\` удалены.
  - `.gitignore` не менялся: `bin/`, `obj/`, `.vs/`, `*.user`, `*.suo`, `*.env` и `appsettings.Development.json` там уже есть.
- Проверено:
  - `dotnet build api\ShiftNote.sln` → `Сборка успешно завершена. Предупреждений: 0, Ошибок: 0`.
  - Запуск `dotnet run --project api\ShiftNote.Api --no-build --launch-profile http` и `curl -i http://localhost:5285/health`:
    ```
    HTTP/1.1 200 OK
    Content-Type: application/json; charset=utf-8

    {"status":"ok"}
    ```
- Ветка: `feature/0-api-core`, запушена в `origin`. Коммиты: `7b26167` (api: каркас ShiftNote.Api и ShiftNote.Shared с эндпоинтом /health), `4388aa3` (docs: заглушки readme компонентов api, client, db, tests).
