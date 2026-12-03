# ПромоБиржа — бэкенд

Маркетплейс рекламы для блогеров и компаний. Рынок — Узбекистан, валюта — UZS.
Модульный монолит на .NET 10, Clean Architecture.

Текущий шаг: **1 из 20 — Бэк 00 «Фундамент и скелет»**.

## 1. Что установить (Windows)

Открой PowerShell и выполни по очереди:

```powershell
winget install Microsoft.DotNet.SDK.10
winget install Git.Git
wsl --install            # нужен Docker Desktop; после этой команды перезагрузи компьютер
winget install Docker.DockerDesktop
```

После установки открой **новое** окно PowerShell и проверь:

```powershell
dotnet --list-sdks       # должна быть строка 10.0.xxx
git --version
docker --version
docker compose version
```

Запусти Docker Desktop и дождись статуса «Engine running».
Редактор — любой: Visual Studio 2022 (17.14+) / 2026, Rider или VS Code с C# Dev Kit.

## 2. Запуск

```powershell
cd "D:\Блогеры\PromoBirzha"
docker compose up -d                       # PostgreSQL, Redis, RabbitMQ, MinIO, Seq
dotnet run --project src/PromoBirzha.Api
```

| Что | Адрес |
|---|---|
| Процесс жив | http://localhost:5080/health/live |
| Готов к трафику (все зависимости отвечают) | http://localhost:5080/health/ready |
| Контракт OpenAPI | http://localhost:5080/openapi/v1.json |
| Логи (Seq) | http://localhost:8081 |
| RabbitMQ | http://localhost:15672 (promobirzha / promobirzha_dev) |
| MinIO (S3 API, без веб-консоли) | http://localhost:9000 (promobirzha / promobirzha_dev) |

Пароли выше — только для локального Docker, порты открыты лишь на 127.0.0.1.

## 3. Тесты

```powershell
dotnet test
```

- **Первый запуск** создаст файл контракта `openapi/v1.json`, и один тест упадёт с сообщением «файл создан». Это нормально: запусти ещё раз и закоммить файл.
- Тест `PostgresHealthCheckTests` поднимает PostgreSQL в контейнере, ему нужен запущенный Docker Desktop. Без Docker: `dotnet test --filter "Category!=Docker"`.

## 4. Git и GitHub

```powershell
git init -b main
git add .
git commit -m "chore: initial skeleton"
git checkout -b phase-00
```

Создай пустой репозиторий на GitHub, подключи его (`git remote add origin ...`), отправь `main` и `phase-00` и открой pull request `phase-00 → main`. CI запустится сам: сборка, тесты, поиск секретов (gitleaks), уязвимые пакеты, CodeQL, проверка ломающих изменений контракта.

## Фронтенд (`web/`)

Нужен Node.js 22+: `winget install OpenJS.NodeJS.LTS`, затем новое окно PowerShell.

```powershell
cd "D:\Блогеры\PromoBirzha\web"
npm ci                 # установка ровно тех версий, что в package-lock.json
npm run dev            # http://localhost:5173, запросы /api и /health идут в API на :5080
npm run dev:mocks      # то же, но на заглушках MSW — API запускать не нужно
npm run check          # линтер + типы + тесты
npm run build          # продовая сборка в web/dist
```

Бэкенд поменял контракт → в `web/` выполнить `npm run api:generate` и закоммитить `src/shared/api/schema.d.ts`.

## Definition of Done фазы 00

| Пункт | Чем подтверждается |
|---|---|
| `docker compose up` + `dotnet run` поднимают API на чистой машине | Раздел 2; `/health/ready` отвечает `Healthy` |
| `Domain` не ссылается ни на один NuGet | `ArchitectureTests` |
| Любая ошибка API несёт `traceId`, найденный в логе | `ProblemDetailsTests` (+ вручную: traceId из ответа ищется в Seq) |
| gitleaks и CodeQL в CI зелёные, закоммиченный секрет роняет сборку | `.github/workflows/ci.yml`, `codeql.yml` |
| В логах нет токенов и паролей | `SensitiveDataMaskingTests` |
| Ломающее изменение OpenAPI роняет CI | `OpenApiContractTests` + oasdiff на PR |

## Структура

```
src/
  PromoBirzha.SharedKernel   Money, Currency, Result, Error — без NuGet
  PromoBirzha.Domain         сущности, без NuGet
  PromoBirzha.Application    сценарии (с фазы 1)
  PromoBirzha.Infrastructure проверки здоровья, маскирование логов, интеграции
  PromoBirzha.Api            HTTP, ProblemDetails, OpenAPI, health
tests/
  PromoBirzha.UnitTests
  PromoBirzha.Api.IntegrationTests
docs/adr/                    решения и отвергнутые варианты
openapi/v1.json              контракт для фронтенда
```

## Конфигурация в проде

Никаких секретов в файлах. Только переменные окружения:
`ConnectionStrings__Postgres`, `ConnectionStrings__Redis`, `Infrastructure__RabbitMqUri`, `Infrastructure__MinioEndpoint`, `ASPNETCORE_ENVIRONMENT=Production`.
В Production `/openapi/v1.json` не публикуется.
