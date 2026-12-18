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
(исполнитель дописывает: что сделано, как проверено, ветка/коммит)
