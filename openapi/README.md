# Контракт API

`v1.json` — опубликованный контракт бэкенда, единственный источник правды для фронтенда.

- Файл создаётся тестом `OpenApiContractTests` при первом запуске `dotnet test`. Закоммить его.
- Изменил эндпоинт намеренно: `UPDATE_OPENAPI=1 dotnet test` (PowerShell: `$env:UPDATE_OPENAPI=1; dotnet test; Remove-Item Env:UPDATE_OPENAPI`), закоммить файл и предупреди фронт.
- На pull request oasdiff сравнивает файл с базовой веткой и роняет CI при ломающем изменении.
- Контракт фазы N замораживается до начала фазы N.
