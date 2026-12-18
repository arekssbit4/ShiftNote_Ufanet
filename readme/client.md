# Клиент — ShiftNote.Client

Десктоп-приложение оператора: WinForms-хост с `BlazorWebView` (WebView2), интерфейс на Blazor в тёмной теме. С API общается по HTTP, авторизация по JWT.

- solution и проекты: `client\`, WinForms-хост — `client\Host\`

Каркас клиента создан: `client\ShiftNote.Client.sln`, `Host\` и `UI\`.
Сборка и запуск оболочки проверены на этапе 0; отрисовка UI, авторизация,
напоминания и очистка локальных данных требуют отдельной приёмки.
