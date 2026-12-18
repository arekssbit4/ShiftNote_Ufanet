# API — ShiftNote.Api

Backend ShiftNote на ASP.NET Core Web API (`net8.0`): аутентификация, заметки по звонкам, перезвоны, фильтры и поиск. Общие DTO и контракты — в библиотеке `ShiftNote.Shared`.

- solution: `api\ShiftNote.sln`, проекты `ShiftNote.Api` и `ShiftNote.Shared`
- запуск: `dotnet run --project api\ShiftNote.Api` (адрес из `Properties\launchSettings.json`, по умолчанию `http://localhost:5285`)
- проверка: `GET http://localhost:5285/health` → `200`, `{"status":"ok"}`

Статус: каркас этапа 0, реализован только `/health`.
