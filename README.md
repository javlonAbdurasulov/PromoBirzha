# ПромоБиржа — бэкенд

Маркетплейс рекламы для блогеров и компаний. Рынок — Узбекистан, валюта — UZS.
Модульный монолит на .NET 10, Clean Architecture.

Текущий шаг: **10 из 20 — Фронт 03 «Оплата через эскроу»**.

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
docker compose up -d                       # PostgreSQL, Redis, RabbitMQ, MinIO, Seq, Mailpit
dotnet run --project src/PromoBirzha.Api   # в Development миграции применяются при старте
```

| Что | Адрес |
|---|---|
| Процесс жив | http://localhost:5080/health/live |
| Готов к трафику (все зависимости отвечают) | http://localhost:5080/health/ready |
| Контракт OpenAPI | http://localhost:5080/openapi/v1.json |
| Логи (Seq) | http://localhost:8081 |
| RabbitMQ | http://localhost:15672 (promobirzha / promobirzha_dev) |
| Файлы: MinIO через files-proxy (S3 API, без веб-консоли) | http://localhost:9000 (API: promobirzha-api / promobirzha_api_dev; root promobirzha / promobirzha_dev — только для minio-setup) |
| Письма (Mailpit): подтверждение почты, сброс пароля | http://localhost:8025 |

Пароли выше — только для локального Docker, порты открыты лишь на 127.0.0.1.

## 3. Тесты

```powershell
dotnet test
```

- **Первый запуск** создаст файл контракта `openapi/v1.json`, и один тест упадёт с сообщением «файл создан». Это нормально: запусти ещё раз и закоммить файл.
- Тест `PostgresHealthCheckTests` поднимает PostgreSQL в контейнере, ему нужен запущенный Docker Desktop. Без Docker: `dotnet test --filter "Category!=Docker"`.

## База данных и миграции

Схема меняется только миграциями EF Core. Инструмент `dotnet-ef` закреплён в `.config/dotnet-tools.json`:

```powershell
dotnet tool restore                        # один раз после клонирования
dotnet ef migrations add <ИмяМиграции> --project src/PromoBirzha.Infrastructure --startup-project src/PromoBirzha.Api --output-dir Persistence/Migrations
```

- Локально (`Development`) и в тестах миграции применяются при старте API (`Database:MigrateOnStartup`).
- В проде — отдельным шагом деплоя, а не каждым экземпляром API.
- CI падает, если модель поменяли, а миграцию не создали (`dotnet ef migrations has-pending-model-changes`).

## Каталог блогеров

`GET /api/catalog/bloggers` — открыт без входа. Одна площадка за раз (`platform`, по умолчанию telegram) и один формат
(`format`, по умолчанию первый формат площадки): в каталоге только блогеры, у которых есть цена этого формата.
Один блогер — одна строка. Фильтры: `q` (имя, тематика, аккаунт), `city`, `minViews`, `minSubscribers`,
`maxPrice` (в минимальных единицах, строкой), `freeFrom`/`freeTo`, `verifiedOnly`; сортировка `sort`
(`recommended`, `priceAsc`, `viewsDesc`, `subscribersDesc`); страницы `page`, `pageSize` (до 50).
`GET /api/catalog/facets?platform=` — частые города и тематики для фильтров.

Экран — `/catalog` (ссылка «Блогеры» в шапке): вкладки площадок, форматы, фильтры сбоку (на телефоне — по кнопке),
один блогер на строку, страницы. Все фильтры — в адресе страницы, подборку можно отправить ссылкой.

Страницы кэшируются в Redis (`Catalog:CacheSeconds`) и сбрасываются сразу после любого изменения профилей.
Redis не отвечает — каталог читается из базы. Как устроено — `docs/adr/0011-catalog.md`.

**Демо-данные.** Чтобы каталог не был пустым при разработке, в `appsettings.Development.json` поставь
`"DemoData": { "Seed": true }` и запусти API один раз — появятся 36 демо-блогеров (повторный запуск ничего не добавит).
Или без правки файла: `dotnet run --project src/PromoBirzha.Api -- --DemoData:Seed=true`.

## Деньги и заказы

Компания пополняет баланс → отправляет блогеру заявку с тематикой и задачей (деньги не списываются, ADR 0022) →
блогер принимает (цена из прайса уходит в эскроу; если блогер берёт часть наличными — только часть через сайт, ADR 0021;
не хватило денег — у компании 24 часа оплатить) или отказывается → после дня выхода присылает ссылку
на пост → компания подтверждает (или через 72 часа автоматически) → оплата через сайт приходит на баланс блогера,
с баланса списывается фиксированный сбор платформы, и блогер выводит деньги на банковский счёт.
Отказ, отмена или молчание блогера 48 часов возвращают деньги компании. Как устроено — `docs/adr/0012-escrow-payments.md`.

Экраны: «Баланс» (`/wallet`) — пополнение у компании, вывод на счёт у блогера, история; «Заказы» (`/orders`) —
сначала те, где ход за вами; заказ оформляется кнопкой «Заказать» у цены в профиле блогера. Выплаты сотрудник
проводит в `/admin`.

Способы оплаты — `Payments:Methods`: `Sandbox` (локально: `POST /api/wallet/top-ups/{id}/sandbox-complete` зачисляет
без оплаты, в Production запрещён), `Payme` и `Click`. Пополнение создаётся с `method`, в ответе `paymentUrl` — страница
оплаты системы. Payme и Click сами сообщают об оплате: `POST /api/payments/payme`, `/api/payments/click/prepare` и
`/complete` — эти адреса указываются в кабинетах систем. Фискальные чеки — раздел `Fiscal` (данные от бухгалтера),
ссылка на чек — `receiptUrl` в пополнении. Сверка платежей — раз в сутки и кнопкой в `/api/admin/payments/reconciliation`.
Экраны — `docs/adr/0017-payments-web-and-legal.md`; документы — `/legal/terms`, `/legal/privacy`. Как устроено — `docs/adr/0016-real-payments.md`. Выплаты сотрудник отмечает в `/api/admin/payouts` после перевода в банке.

## Переписка, споры и отзывы

В каждом заказе есть переписка: компания и блогер пишут друг другу, новые сообщения приходят сразу (SignalR,
`/hubs/orders`). Если пост не по задаче, компания до конца времени на проверку открывает спор — деньги замораживаются,
решает модератор в `/admin`: блогеру или возврат компании. После выполненного заказа стороны оставляют отзывы;
рейтинг блогера (средняя оценка, число отзывов и сделок) виден в каталоге и профиле.

Экраны: переписка — внизу карточки заказа (`/orders/:id`), непрочитанные — счётчиком у «Заказы»;
спор открывает компания кнопкой «Не согласна с постом»; модератор разбирает споры в `/admin` → «Разобрать»
(`/admin/disputes/:id`); отзыв — в карточке выполненного заказа; отзывы компаний — в профиле блогера. Как устроено —
`docs/adr/0013-chat-disputes-reviews.md`.

## Уведомления и журнал действий

Письма и уведомления сохраняются вместе с изменением (outbox) и уходят через RabbitMQ: если брокер или почта
недоступны, они дождутся и придут. Колокольчик — `GET /api/notifications` и событие `notificationAdded` в хабе
`/hubs/orders`; куда ещё слать (почта, Telegram) по категориям — `/api/notifications/settings`.
Панель RabbitMQ: http://localhost:15672 (логин и пароль — из `docker-compose.yml`), неразобранные события — в очередях `*.dead`.

Telegram локально: создайте бота у @BotFather и задайте в user-secrets проекта API
`Telegram:Mode=Polling`, `Telegram:BotToken`, `Telegram:BotUsername` (без @). Токен в файлы не кладите.

Экраны: колокольчик в шапке, все уведомления — `/notifications`, куда присылать и подключение Telegram —
`/settings/notifications`, журнал — блок «Журнал действий сотрудников» в `/admin` (только админ).

Журнал действий сотрудников (выплаты, споры, владение площадками) — `GET /api/admin/audit`, только админ с 2FA;
изменить или удалить записи нельзя даже из базы. Как устроено — `docs/adr/0014-outbox-notifications-audit.md`.

## Файлы и проверка статистики

Файлы (фото профиля, обложка, логотип, скриншоты статистики, вложения в переписке) браузер кладёт прямо в MinIO
по короткой ссылке: `POST /api/files` → `PUT` по `uploadUrl` → `POST /api/files/{id}/complete`. Потом файл проверяется
из очереди: тип по содержимому, удаление EXIF и других метаданных из фото, антивирус ClamAV. Показывается только
проверенный — через `GET /api/files/{id}/content` с проверкой доступа.

Изоляция хранилища (ADR 0026): MinIO живёт в закрытой сети `storage` — без выхода в интернет и без доступа к базе,
Redis и RabbitMQ; своего порта наружу у него нет. Браузер и API ходят к нему через `files-proxy` (nginx) на
http://localhost:9000: тот пропускает только чтение, загрузку и удаление объектов, режет тело больше 110 МБ, прячет
админку MinIO и добавляет `nosniff` и CSP `sandbox`. API работает не под root, а под пользователем `promobirzha-api`
с политикой `files-only` (`deploy/minio/app-policy.json`): только объекты бакета `promobirzha`. Бакет и пользователя
при каждом `docker compose up` создаёт `minio-setup` (`deploy/minio/setup.sh`). Контейнеры MinIO и прокси — с файловой
системой только для чтения, без прав Linux и с лимитами памяти и процессов. Тесты (Testcontainers) поднимают свой MinIO под root.

Локально: `docker compose up -d` поднимает MinIO (http://localhost:9000 через files-proxy) и ClamAV (порт 3310, первый старт — пара минут,
нужно ~1,5 ГБ памяти). Если ClamAV не помещается, в `appsettings.Development.json` поставь `Antivirus:Mode` = `Off` —
только для своей машины.

Статистика по скриншотам: блогер по подтверждённой площадке подаёт заявку
(`POST /api/blogger/channels/{id}/stats-reviews`), модератор проверяет в `/api/moderation/stats-reviews`.
Как устроено — `docs/adr/0015-files-and-stats-proof.md`.

Закрытые файлы (скриншоты, вложения) фронт показывает по ссылке из `GET /api/files/{id}/link`: картинка и видео
в браузере не передают токен входа, поэтому сначала берётся короткая ссылка, потом файл грузится прямо из MinIO.

Экраны: фото профиля и обложка — блок «Фото и обложка» в `/blogger`, логотип — в `/company`; охваты по скриншотам —
у каждой подтверждённой площадки в `/blogger`; очередь проверки — блок «Проверка охватов» в `/admin`; вложения —
скрепка в переписке заказа. Загрузка идёт с прогрессом, сбой повторяется с упавшего шага. В `npm run dev:mocks`
файлы «хранятся» в памяти вкладки, файл с `virus` в имени заглушка отклоняет.

## Вход и учётные записи

Как устроено и почему — `docs/adr/0007-authentication.md`. Коротко для фронта:

- Access JWT (10 минут) приходит в теле ответа, хранится только в памяти и уходит в `Authorization: Bearer …`.
- Refresh-токен — только в cookie `__Secure-refresh` (`HttpOnly; Secure; SameSite=Strict; Path=/api/auth`). В тело ответа не попадает.
- `POST /api/auth/refresh` и `POST /api/auth/logout` требуют заголовок `X-CSRF-Protection: 1`.
- Ошибки — ProblemDetails с полем `code` (`auth.invalid_credentials`, `auth.locked_out`, `validation.failed` …), ошибки полей — в `errors`. На 429 есть заголовок `Retry-After`.
- Ссылки в письмах ведут на фронт: `/confirm-email#token=…` и `/reset-password#token=…`. Токен во фрагменте после `#`, фронт отправляет его POST-запросом.

Сделать пользователя админом (до появления админки), в psql или любом клиенте PostgreSQL:

```sql
UPDATE users SET "Role" = 'Admin' WHERE "Email" = 'you@example.com';
```

Админ попадает в админские эндпоинты только после входа со вторым фактором (2FA).

Свои данные — `GET /api/me/export` (JSON-файл), удаление аккаунта — `POST /api/me/delete`, согласие с новой
редакцией документов — `GET`/`POST /api/me/legal`. Как устроено — `docs/adr/0018-pre-launch-hardening.md`.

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

## Definition of Done фазы 01а

| Пункт | Чем подтверждается |
|---|---|
| Повтор старого refresh-токена отзывает все сессии семейства | `RefreshTokenTests.Reusing_an_old_refresh_token_revokes_the_whole_session` |
| Окно на гонку вкладок не выкидывает пользователя | `RefreshTokenTests.Old_token_inside_the_race_window_…` |
| Серия неудачных входов получает 429 и временную блокировку | `BruteForceProtectionTests` |
| Ответ на сброс пароля одинаковый для существующего и несуществующего email | `AuthFlowTests.Forgot_password_answers_the_same_…` |
| Админ без 2FA не попадает в админские эндпоинты | `TwoFactorTests.Admin_reaches_admin_endpoints_only_…` |
| Поле, которого нет во входном DTO (role, rating), игнорируется | `AuthFlowTests.Fields_missing_from_the_input_dto_are_ignored` |
| Пользователь не может отозвать чужую сессию | `SessionTests.User_manages_own_sessions_…` |
| Токены и пароли не попадают в логи | `RefreshTokenTests.Tokens_and_passwords_never_reach_the_logs` |

## Definition of Done фазы 06 (фронтенд)

| Пункт | Чем подтверждается |
|---|---|
| Фото профиля загружается с прогрессом, проверяется и встаёт в профиль; убрать можно | `pages/blogger/files.test.tsx` → «фото профиля и обложка» |
| Неподходящий тип или размер не уходит на сервер; отклонённый антивирусом файл не показывается | там же, `features/files/files.test.ts` |
| Охваты по скриншотам: только по подтверждённому аккаунту, без файлов не отправить, после — «на проверке» | `pages/blogger/files.test.tsx` → «охваты по скриншотам» |
| Модератор видит, какие цифры изменились, смотрит скриншоты, подтверждает свои цифры или отклоняет с причиной | `pages/admin/statsReviews.test.tsx` |
| Вложение в переписке: без текста, до 5 файлов, пока грузится — не отправить; модератор файлы не прикладывает | `pages/orders/attachments.test.tsx` |
| Логотип компании | `pages/company/company.test.tsx` |
| Закрытый файл открывается только по короткой ссылке (`/api/files/{id}/link`): сторона заказа — да, чужой — 404, без входа — 401 | `FilesTests.A_chat_attachment_…` |

## Definition of Done: работы блогера по ссылке (ADR 0046)

| Пункт | Чем подтверждается |
|---|---|
| Ссылки Instagram, TikTok, YouTube и Telegram открываются на сайте, чужие и короткие — нет | `features/profile/embeds.test.ts` |
| Низ окна Instagram не виден, видео не обрезано | там же, замер настоящего окна 26.12 |
| Чужие окна — только на вкладке «Работы»; комментарий, кнопка, листание | `pages/public/public.test.tsx` |
| Обложка с площадки в форме видео, без обрезки; видео Instagram играет с одного нажатия, после закрытия замолкает | `pages/public/works.test.tsx` |
| Комментарий необязателен, до 300 символов | `PortfolioDomainTests`, `PortfolioTests`, `pages/blogger/stats.test.tsx` |
| На андроиде кнопка просит приложение Instagram | `features/profile/embeds.test.ts` |

## Definition of Done: допы к заказу и персональная цена (ADR 0044, 0045)

| Пункт | Чем подтверждается |
|---|---|
| Принятый доп заморожен вместе с заказом и вместе с ним выплачен | `AddonsTests.Accepted_addon_is_frozen…` |
| Возврат отдаёт и доп | `AddonsTests.Refund_returns_the_addon…` |
| Не хватило денег — ничего не меняется, доп ждёт | `AddonsTests.Without_money_nothing_changes` |
| Два согласия сразу и согласие вместе со ссылкой на пост не удваивают деньги | `AddonsTests.Answers_at_the_same_time…` |
| Отказ, «забрать», повтор запроса, чужие, лимиты | `AddonsTests.Declined_withdrawn_repeated…`, `AddonDomainTests` |
| Персональная цена — одному заказчику и пока она ниже прайса | `AddonsTests.Personal_price_works_for_one_customer…` |
| Экраны: предложить, согласиться, пополнить, назначить и убрать цену | `pages/orders/addons.test.tsx` |

## Definition of Done: вход через Google (ADR 0042)

| Пункт | Чем подтверждается |
|---|---|
| Регистрация с ролью и согласиями, повторный вход в тот же аккаунт, пароль можно задать | `GoogleSignInTests.New_company_registers…` |
| Чужой аккаунт по почте не занять; подключение — с письмом | `GoogleSignInTests.Existing_account_is_linked_only…` |
| Неподтверждённый аккаунт достаётся владельцу почты без старого пароля | `GoogleSignInTests.Unconfirmed_account_goes…` |
| Код из приложения нужен и после Google | `GoogleSignInTests.Second_factor_is_still_required` |
| Подделка, отказ, вход без согласий, выключенный Google | `GoogleSignInTests`, `GoogleIdTokenTests` |
| Кнопки, возвращение с ошибкой, «Задать пароль» | `pages/auth/google.test.tsx` |

## Definition of Done: цену называет блогер, день — потом (ADR 0041)

| Пункт | Чем подтверждается |
|---|---|
| Предложение без цены: блогер называет свою, день выбирают вместе, получается заказ | `PitchesTests.Company_offer_without_a_price…` |
| Две компании одновременно согласились на один день — заказ один, деньги второй не тронуты | `PitchesTests.One_day_goes_to_one_of_two…` |
| Занятый день не назвать, о нём видно до согласия | там же и `pages/offers/pitches.test.tsx` |
| Обычная реклама в предложениях — со своей ценой или без неё (ADR 0043) | там же и `pages/offers/offers.test.tsx` |
| Задание без бюджета принимает любую цену | `TasksTests.Task_without_a_budget…` |

## Definition of Done: предложения блогеров, торг и заказ (ADR 0040)

| Пункт | Чем подтверждается |
|---|---|
| Торг по очереди, заказ по последней цене, деньги заморожены один раз | `PitchesTests.Bargain_ends_with_a_paid_order…` |
| Не хватило денег — заказ ждёт оплаты; прайс на сделку не влияет | `PitchesTests.Without_money_the_order_waits…` |
| Названную цену можно забрать; лимиты и исключение для разговора | `PitchesTests.Named_price_can_be_taken_back…` |
| Чужим не видно, поздний ответ и неподтверждённая площадка — отказ | `PitchesTests.Strangers_late_answers…` |
| Одновременные ответы — не больше одного заказа | `PitchesTests.Two_answers_at_once…` |
| Форма, встречная цена, согласие, смена условий на открытой странице | `pages/offers/pitches.test.tsx` |

## Definition of Done: предложения компаний блогерам (ADR 0039)

| Пункт | Чем подтверждается |
|---|---|
| Телефоны и переписка открываются после «Интересно» и закрываются вместе с разговором | `OffersTests.Phones_and_chat_open_only…` |
| Лимиты: 10 в день, одному блогеру раз в 30 дней; повтор запроса не создаёт второе | `OffersTests.Company_cannot_flood…` |
| Забранное блогеру не видно, чужое — «не найдено» | `OffersTests.Withdrawn_offer_disappears…` |
| Опоздавший ответ и неверные поля — с понятной причиной | `OffersTests.Late_answer_and_wrong_fields…` |
| Форма, ответ, переписка с повтором, завершение разговора | `pages/offers/offers.test.tsx` |

## Definition of Done: отчёт по рекламе (ADR 0038)

| Пункт | Чем подтверждается |
|---|---|
| Цифра принимается только в свой срок, исправляется сутки, не убывает; оплата от отчёта не зависит | `AdReportTests.Each_number_is_accepted_only_in_its_own_time…` |
| Опоздавшая цифра не принимается, у сторис нет недельной | `AdReportTests.Late_day_number_is_refused…` |
| Присылает только блогер; посторонним не видны ни отчёт, ни скриншот | `AdReportTests.Only_the_blogger_submits…` |
| Напоминание одно на цифру, о старых заказах не пишем | `AdReportTests.Blogger_is_reminded_once…` |
| Форма, исправление, источник цифры, PDF после загрузки скриншотов | `pages/orders/report.test.tsx` |

## Definition of Done: мои блогеры и повтор заказа (ADR 0037)

| Пункт | Чем подтверждается |
|---|---|
| Избранное и прошлые заказы на сервере, избранное у каждого своё, себя добавить нельзя | `MyBloggersTests` |
| Сердце отмечается сразу, при отказе сервера возвращается; гостю не видно | `pages/saved/saved.test.tsx` |
| Повтор: тема и задача вписаны, видны прежняя и новая цена, день выбирает заказчик | `pages/saved/saved.test.tsx` |
| Формат больше не продаётся, @имя сменилось, окно закрыли | `pages/saved/saved.test.tsx` |

## Definition of Done: задания и отклики (ADR 0036)

| Пункт | Чем подтверждается |
|---|---|
| Выбор — принятый заказ по цене отклика, деньги заморожены, повтор не списывает второй раз, выплата за вычетом сбора | `TasksTests.Chosen_reply_becomes_a_paid_order…` |
| Не хватило денег — ждёт оплаты; неоплаченный освобождает место | `TasksTests.Without_money_the_order_waits…` |
| Два выбора на последнее место не проходят оба | `TasksTests.Two_choices_for_the_last_place…` |
| Чужие цены и телефон не видны, чужое задание — 404 | `TasksTests.Bloggers_do_not_see_each_others_prices…` |
| Подтверждённая площадка, свободный день, разумная цена, дневной лимит | `TasksTests.Reply_needs…`, `New_replies_are_limited…` |
| Формы, лента, выбор, закрытие, подсказки блогеру | `pages/tasks/tasks.test.tsx` |

## Definition of Done: страница компании (ADR 0035)

| Пункт | Чем подтверждается |
|---|---|
| Сделки, оценка и отзывы блогеров; без телефона, юр. названия и ИНН | `TrustTests.Company_page_shows_deals_and_blogger_reviews_without_private_details` |
| Гостю — 401, удалённый аккаунт и чужой id — 404 | `TrustTests.Company_page_is_for_signed_in_users_and_disappears_with_the_account` |
| Из заявки — на страницу и обратно; оценка под названием заказчика | `pages/public/company.test.tsx` → «блогер из заявки…» |
| Новая компания — «новая на платформе»; отзывы по страницам | там же |
| Компания видит свою страницу глазами блогера | там же → «компания смотрит свою страницу…» |

## Definition of Done: даты по площадкам и аудитория по площадке (ADR 0033)

| Пункт | Чем подтверждается |
|---|---|
| Даты у каждой площадки, пустой список — всем, без площадок нельзя, удаление площадки убирает её даты | `ProfileDomainTests.Each_channel_has_its_own_free_days…`, `Free_days_need_a_channel` |
| Заказ — только на свободный день своей площадки; даты площадок в ответах | `BloggerProfileTests.Free_days_are_set_per_channel_and_orders_follow_them`, `OrderTests.A_day_is_free_only…` |
| Аудитория: группы площадки, Telegram — только языки | `ProfileMediaDomainTests`, `ProfileExtrasTests` (Telegram, Instagram) |
| Кабинет: площадки, «Сделать как в …», «всем площадкам», один запрос | `pages/blogger/cabinet.test.tsx` → «календарь по площадкам…» |
| Форма: мужчины → женщины сами, ползунок, 7 групп, языки Telegram | `pages/blogger/files.test.tsx`, `features/profile/audience.test.ts` |
| Профиль: полоса пола, возраст полосками, языки | `pages/public/public.test.tsx` |

## Definition of Done: чей ход в заказе и список заказов (ADR 0032)

| Пункт | Чем подтверждается |
|---|---|
| Ход, подпись и срок для каждого статуса и стороны; «до конца 21 декабря», «осталось 5 ч», «во вторник» | `features/orders/orderNext.test.ts` |
| Вкладки «Нужно ваше действие / В работе / Закрытые / Все», первая непустая, пустая вкладка объясняет | `pages/orders/orders.test.tsx` → «список вкладками…», «блогер: заявка со сроком меньше суток…», «нечего делать…» |
| В шапке — число заказов, ждущих вашего действия | `pages/orders/trust.test.tsx`, `orders.test.tsx` |
| Непрочитанные по каждому заказу считает база; закрытые остаются в списке | `TrustTests.The_order_list_counts_unread_messages_for_each_order_and_keeps_closed_ones` |
| Открытые заказы — частичными индексами, все; закрытые — последние 50 | миграция `OrdersOpenIndexes`, замеры в ADR 0032 |

## Definition of Done правок к партии 11 — особые дни, шапка, кошелёк (ADR 0031)

| Пункт | Чем подтверждается |
|---|---|
| Особое число на день, сброс к прайсу, проверки; чистка при смене прайса и удалении площадки | `DayLimitDomainTests` |
| В особый день мест меньше, чем в прайсе: вторая заявка закрывается; `dayLimits` в профиле | `PaymentsTests.A_special_day_takes_fewer_ads_than_the_price_says` |
| Кабинет: «Применить к N дням», подпись под датой, «как в прайсе» | `pages/blogger/dayLimits.test.tsx` |
| Главная для вошедших, аватар → профиль | `home.test.tsx`, `AccountChip.test.tsx` |
| Несохранённая анкета: пометка и вопрос перед уходом | `pages/blogger/unsaved.test.tsx` |
| Число активных заказов в шапке | `pages/orders/trust.test.tsx` |
| В «Заморожено» видно заказ и статус | `pages/wallet/wallet.test.tsx` |
| Прайс без галочек: цена у формата сразу, пусто — не продаётся; «реклам в день» кнопками; закреп и наличные по ссылке, «Убрать» | `pages/blogger/cabinet.test.tsx` → «цены без галочек…», «у Instagram все форматы сразу…», «наличную часть можно убрать…» |

## Definition of Done партии 11 — профиль, этап 2: вкладки, галерея, аудитория, видео (ADR 0030)

| Пункт | Чем подтверждается |
|---|---|
| Правила аудитории, галереи и примера к цене; подтверждение аудитории модератором | `ProfileMediaDomainTests` |
| Длина видео из `mvhd` | `MediaMetadataTests.Mp4_duration_is_read_from_mvhd` |
| Аудитория со слов блогера видна заказчику; пример — публикация той же площадки | `ProfileExtrasTests` |
| Галерея по порядку и публично, убранный файл скрыт; видео длиннее 30 с отклоняется | `FilesTests.Gallery_and_intro_video_are_shown_publicly_and_a_long_video_is_rejected` |
| Вкладки, аудитория с пометкой уровня, «Пример» у цены, вкладка в адресе | `public.test.tsx` |
| Галерея, видео-визитка, аудитория в кабинете и в заявке на проверку | `files.test.tsx`, `audience.test.ts` |

## Definition of Done партии 10 — профиль блогера подробнее (ADR 0029)

| Пункт | Чем подтверждается |
|---|---|
| Ссылки только на публикации четырёх площадок, подпись и просмотры проверяются; работа из сделки | `PortfolioDomainTests` |
| Языки и блоки «О себе» сохраняются, старый клиент их не стирает, видны заказчику | `PortfolioTests.Story_blocks_and_languages_are_saved_and_shown_to_customers` |
| Фильтр каталога по языку | `PortfolioTests.Catalog_filters_by_content_language`, `catalogFilters.test.ts` |
| До 9 работ, чужие не изменить | `PortfolioTests.Blogger_adds_up_to_nine_works_with_links_to_the_four_platforms` |
| Завершённая сделка — работа «подтверждено сделкой», один раз, первой | `PortfolioTests.Completed_deal_becomes_a_confirmed_work_once_and_comes_first`, `orders.test.tsx` |
| Профиль: язык, лучшие работы, плеер YouTube по нажатию, «Подробнее о блогере» | `public.test.tsx` |
| Анкета и «Лучшие работы» в кабинете | `stats.test.tsx` → «анкета: языки и блоки» |

## Definition of Done партии 9 — скорость, этап 2: статистика и мотивация (ADR 0028)

| Пункт | Чем подтверждается |
|---|---|
| Правила значков и уровней | `StatsRulesTests` |
| Сделка попадает в цифры главной и уровень блогера | `StatsTests.Completed_deal_puts_the_blogger_among_leaders_and_counts_on_the_home_page` |
| Быстрые ответы — значок в каталоге и профиле | `StatsTests.Quick_answers_give_the_fast_responder_badge_in_catalog_and_profile` |
| Посетители (один за день, свой не считается), показы (заранее загруженные — нет), место в каталоге | `StatsTests.Blogger_sees_visitors_impressions_and_place_but_not_own_or_prefetched_views` |
| Без Redis — «цифры недоступны», главная работает | `StatsTests.Without_redis_the_cabinet_says_counters_are_unavailable_instead_of_zero` |
| SQL статистики и места в поиске | прогон на PostgreSQL 16 (ассистент), интеграционные тесты |
| Главная: цифры, подборки во вкладках, частые тематики | `home.test.tsx` → «площадка в цифрах и подборки» |
| Кабинет «Статистика», подсказка цены в прайсе | `stats.test.tsx` |
| Значки и отметка просмотра в профиле; пометка заранее загруженной страницы | `public.test.tsx`, `catalog.test.tsx` |
| Заполненность профиля; уменьшение фото до загрузки | `completeness.test.ts`, `shrinkImage.test.ts` |
| SignalR и библиотеки — отдельными файлами | `npm run build` (index 49 КБ, react, query, signalr отдельно) |

## Definition of Done партии 8 — скорость, этап 1 (ADR 0027)

| Пункт | Чем подтверждается |
|---|---|
| Не больше 20 на странице; листание до 1000 строк (по 5 — 200 страниц) | `CatalogFilterTests.Page_size_is_at_most_20_and_pages_reach_the_first_thousand_rows`, `catalogFilters.test.ts` |
| Выбор «по 5/10/15/20»: в запросе, в адресе, запоминается | `catalog.test.tsx` → «по сколько на странице» |
| Публичное чтение сжато (br, gzip) и отвечает 304 по ETag; кабинет — без сжатия и ETag | `PublicReadsTests` |
| Следующая страница каталога и профиль грузятся заранее; шапка профиля — сразу | `catalog.test.tsx` → «сортировка и страницы», «профиль начинает грузиться при наведении» |
| React Compiler включён, все тесты и сборка проходят | `vite.config.ts`, `npm run check`, `npm run build` |

## Definition of Done правок интерфейса, партия 7 (ADR 0026)

| Пункт | Чем подтверждается |
|---|---|
| MinIO в закрытой сети без выхода наружу, снаружи только прокси; API не под root | `docker-compose.yml`, `deploy/minio/*`, `deploy/files-proxy/nginx.conf`; прогон прокси: GET/PUT/DELETE — 200, POST — 403, `/minio/admin` — 404, 120 МБ — 413, заголовки `nosniff` и CSP `sandbox` |
| Загрузка и показ файлов работают под пользователем `promobirzha-api` | ручная проверка владельцем: `docker compose up -d`, загрузить фото профиля |
| Тематики: 1–3 из списка, без повторов; без поля не меняются; неверные — 400 | `ProfileDomainTests.Topics_are_one_to_three_known_without_repeats`, `BloggerProfileTests.Topics_are_chosen_from_the_list_and_kept_when_not_sent` |
| Каталог фильтрует по тематике, отдаёт `topics`; неизвестная тематика — 400 | `CatalogFilterTests` (тематика), `CatalogTests.Topic_filter_finds_bloggers_who_chose_it`, `catalogFilters.test.ts`, `catalog.test.tsx` → «тематика из списка» |
| Главная: поиск «площадка + тематика» ведёт в каталог с фильтрами; подборки и тематики — ссылки в каталог | `home.test.tsx` |
| Анкета: без тематики не сохраняется, больше трёх не выбрать | `cabinet.test.tsx` → «без профиля — анкета» |

## Definition of Done правок интерфейса, партия 6 (ADR 0025)

| Пункт | Чем подтверждается |
|---|---|
| Адрес аккаунта без «@» понимается с первого раза; телефон не правит поле; ошибка объясняет причину | `ProfileDomainTests.Handle_is_extracted_from_link_or_name`, `Wrong_handle_gets_a_specific_explanation`, `handle.test.ts`, `cabinet.test.tsx` → «адрес площадки» |
| Каталог серый только пока грузится новый список; при ошибке прежний список и «Повторить» | `catalog.test.tsx` → «новый список не пришёл» |
| Зависший запрос заканчивается по таймауту; действие без ответа — «не знаем, выполнилось ли» | `network.test.ts` |
| После обрыва и после 409 заказ перечитывается, кнопка «Принять» не предлагается снова | `orders/network.test.tsx` |
| Повтор и одновременные повторы шагов заказа двигают деньги один раз | `PaymentsTests.Repeated_order_actions_after_a_lost_answer_move_money_once` |
| Плашка «Нет интернета» | `OfflineBanner.test.tsx` |

## Definition of Done правок интерфейса, партия 5 (ADR 0024)

| Пункт | Чем подтверждается |
|---|---|
| У площадки видно, на какое число цифры; старше 30 дней — «давно не обновлялось» | `public.test.tsx` → «открывается без входа» |
| «Цифры прежние» сдвигает только дату, уровень проверки остаётся; чужую площадку не тронуть | `ProfileDomainTests.Confirming_numbers_moves_only_the_date_and_keeps_the_check_level`, `BloggerProfileTests.Blogger_confirms_numbers_are_still_actual_and_only_the_date_moves`, `BloggerProfileTests.Blogger_cannot_change_another_bloggers_channel_prices_or_dates` |
| В кабинете старые цифры — просьба обновить и две кнопки | `cabinet.test.tsx` → «цифрам больше месяца» |
| «← Каталог» на вложенных страницах; из каталога возвращает с фильтрами, по прямой ссылке — в раздел | `public.test.tsx` → «← Каталог», «пришли из каталога с фильтрами» |

## Definition of Done правок интерфейса, партия 4 (ADR 0023)

| Пункт | Чем подтверждается |
|---|---|
| У каждого формата аккаунта — «реклам в день» (1–20) | `ProfileDomainTests.Each_format_sets_how_many_ads_a_day_it_takes`, `cabinet.test.tsx` |
| Места занимают оплаченные заказы; на последнем месте остальные заявки закрываются, новые не принимаются | `PaymentsTests.A_format_takes_as_many_ads_a_day_as_the_blogger_set` |
| Компания видит места по дням в большом календаре и открывает заявку щелчком по дню | `orders.test.tsx` → «большой календарь» |
| Блогер заказывает рекламу у другого блогера: телефон из анкеты, у себя нельзя, деньги и сбор как у компании | `PaymentsTests.A_blogger_orders_an_ad_of_their_channel_from_another_blogger` |
| Блогер пополняет баланс; в кошельке раздельно «ожидается» и «заморожено» | `PaymentsTests` (пополнение), `wallet.test.tsx` |

## Definition of Done правок интерфейса, партия 3 (ADR 0022)

| Пункт | Чем подтверждается |
|---|---|
| Заявка с тематикой и задачей ничего не списывает; без тематики и телефона компании не отправить | `PaymentsTests.Order_money_goes_…`, `PaymentsTests.Same_request_id_creates_one_request_…`, `orders.test.tsx` |
| Блогер видит тематику и телефон заказчика, принимает — деньги замораживаются, день занят | `orders.test.tsx` → «блогер принимает заказ», `OrderTests.A_request_holds_no_money_until_the_blogger_accepts` |
| Денег не хватило — заявка ждёт оплаты 24 ч, не больше трёх на день; оплатил первый — остальные закрыты | `PaymentsTests.Not_enough_money_waits_for_payment_…`, `OrderTests.Accepted_without_money_…`, `orders.test.tsx` |
| Неоплаченная заявка закрывается по сроку | `PaymentsTests.Unpaid_request_closes_after_the_payment_deadline`, `OrderTests.Unpaid_request_expires_…` |
| Параллельные принятия не тратят больше баланса | `PaymentsTests.Parallel_accepts_never_spend_more_than_the_balance` |
| В истории баланса нет заморозок и возвратов; «В заказах» раскрывается списком | `PaymentsTests.Cash_part_…`, `PaymentsTests.Refund_returns_only_the_online_part_…`, `wallet.test.tsx` |
| Инструкция 2FA при включении и при входе | `SecurityPage.test.tsx` |

## Definition of Done: часть цены наличными и фиксированный сбор (ADR 0021)

| Пункт | Чем подтверждается |
|---|---|
| Блогер в прайсе отмечает, что часть цены берёт наличными; цена остаётся полной | `cabinet.test.tsx` → «часть цены — наличными», `ProfileDomainTests.Part_of_the_price_can_be_taken_in_cash_but_not_all_of_it` |
| Наличными — меньше цены; через сайт остаётся не меньше сбора | `PaymentsTests.Online_part_must_cover_the_fee`, `OrderTests.The_online_part_must_be_left_and_must_cover_the_fee` |
| Компания видит наличную часть в профиле и окне заказа, платит через сайт только остаток | `orders.test.tsx` → «часть цены наличными» |
| В эскроу, возврате и споре — только часть через сайт | `PaymentsTests.Cash_part_bypasses_escrow_…`, `PaymentsTests.Refund_returns_only_the_online_part_and_takes_no_fee` |
| Процента нет: фиксированный сбор списывается с баланса блогера отдельной операцией | `OrderTests.Fixed_fee_is_taken_from_the_blogger_instead_of_a_percent`, `PaymentsTests.Cash_part_bypasses_escrow_…`, `wallet.test.tsx` |
| Деньги сходятся | `AssertLedgerBalancedAsync` во всех тестах денег |

## Definition of Done правок интерфейса, партия 2 (ADR 0020)

| Пункт | Чем подтверждается |
|---|---|
| Блогер выбирает несколько дней (щелчок, протягивание, Shift — диапазон) и делает их свободными или занятыми | `cabinet.test.tsx` |
| «Свободны все, кроме выбранных» и «Заняты все, кроме выбранных» — на год вперёд | `cabinet.test.tsx` |
| Компания видит свободные даты календарём, ближайший день — словами | `public.test.tsx` |
| Над отзывами — оценка, число отзывов и сделок | `trust.test.tsx` |
| «Не удалять, дней»: 0 — никогда | `ProfileDomainTests.Zero_days_means_the_post_is_never_deleted`, `profile.test.ts` |
| Часового пояса в анкете нет; время везде ташкентское, от пояса браузера не зависит | `notifications.test.ts`, `profile.test.ts`, тесты в TZ=America/Los_Angeles |

## Definition of Done правок интерфейса, партия 1 (ADR 0019)

| Пункт | Чем подтверждается |
|---|---|
| Гость видит лендинг; вошедший сразу попадает в кабинет; витрина дизайн-системы — только `/dev/system` в dev | `pages/home/home.test.tsx` |
| В шапке — имя компании или основной @аккаунт блогера, без почты; «Заказы» и «Баланс» на месте | `cabinet.test.tsx` («Кабинет: @aziz_tech»), `company.test.tsx` |
| Кабинет с вертикальными разделами слева; «Безопасность», «Мои данные», «Уведомления» и «Выйти» — внутри | `cabinet.test.tsx`, `company.test.tsx`, `DataPage.test.tsx`, `SecurityPage.test.tsx` |
| Блогер выбирает основной аккаунт; удалил площадку — выбор сброшен | `BloggerProfileTests.Blogger_chooses_the_main_account…`, `cabinet.test.tsx` |
| Меню аккаунта в шапке: разделы кабинета и «Выйти», Escape закрывает | `app/AccountChip.test.tsx` |
| Не выбрал основной аккаунт при нескольких площадках — напоминание в профиле и кнопка «Оставить» | `cabinet.test.tsx`, `BloggerProfileTests` (`primaryChannelChosen`) |
| Публичный профиль: крупно основной @аккаунт, имя под ним, основная площадка первой | `pages/public/public.test.tsx` |
| В каталоге, заказах, переписке, отзывах и уведомлениях блогер — @аккаунт, а не имя | `catalog.test.tsx`, `trust.test.tsx`, `TrustDomainTests` |

## Definition of Done «полезно до запуска» (ADR 0018)

| Пункт | Чем подтверждается |
|---|---|
| Выгрузка своих данных одним JSON без секретов | `AccountDataTests.Export_is_a_json_file…`, `DataPage.test.tsx` |
| Удаление: пароль, выход везде, профиль пропал, почту можно занять снова; нельзя с деньгами или открытым заказом | `AccountDataTests`, `DataPage.test.tsx` |
| Новая редакция документов: кабинет закрыт до согласия, «Мои данные» открыты | `AccountDataTests.New_terms_edition…`, `app/LegalGate.test.tsx` |
| Пароль из утечек отклоняется; сервис утечек молчит — пароль принимается | `BreachedPasswordTests`, `BreachedPasswordsTests` (unit) |
| Несуществующая почта блокируется так же, как настоящая; почта в Redis не хранится | `BreachedPasswordTests.Unknown_address_is_locked…` |
| Токен обновляется за минуту до истечения | `shared/auth/proactive.test.ts` |
| Из MP4 и PDF стёрты координаты, модель телефона, автор; длина файла та же | `MediaMetadataTests` |
| Уведомление о новом отзыве; решения модератора по площадке и статистике — в категории «Профиль и отзывы» | `TrustTests.Reviews_after_completion…` |
| Чек у строки «Пополнение» в истории | `PaymentsTests` (`topUpId`), `wallet.test.tsx` |

## Definition of Done фазы 07 (фронтенд)

| Пункт | Чем подтверждается |
|---|---|
| Выбор способа оплаты; Payme/Click — уход на их страницу, возврат к статусу, «Проверить оплату», чек | `pages/wallet/wallet.test.tsx` → «компания платит через Payme…» |
| Возврат оплаты: статус, чек возврата, операция в истории | там же → «возврат через Click…» |
| Один способ — без выбора; тестовая оплата работает как раньше | там же |
| Реквизиты компании: ИНН проверяется до отправки, уходит без пробелов | `pages/company/company.test.tsx` → «реквизиты» |
| Соглашение и политика: открываются гостю, редакция как в согласии, ссылки из регистрации и подвала | `pages/legal/legal.test.tsx` |
| Пометка «Реклама»: блогер видит требование в заказе, компания — при заказе | `pages/orders/orders.test.tsx` |
| Сверка платежей в админке: запуск администратором, расхождения словами; модератор только смотрит | `pages/admin/reconciliation.test.tsx` |

## Definition of Done фазы 07 (бэкенд)

| Пункт | Чем подтверждается |
|---|---|
| Payme: сценарии песочницы, зачисление один раз, чек по SetFiscalData, отмена с возвратом | `ProviderPaymentsTests.Payme_sandbox_scenarios_…` |
| Payme: потраченные деньги не отменяются, таймаут 12 часов | `ProviderPaymentsTests.Payme_cannot_cancel_…` |
| Click: подпись, сумма, счёт, действие, повтор, чек через Merchant API | `ProviderPaymentsTests.Click_prepare_and_complete_…` |
| Click: ошибка списания отменяет попытку, новая проходит | `ProviderPaymentsTests.Click_failed_debit_…` |
| Сверка закрывает просроченное и сообщает о расхождениях в журнал и администраторам | `ProviderPaymentsTests.Reconciliation_…` |
| ИНН и юридическое название компании | `ProviderPaymentsTests.Company_saves_…` |
| Подписи, адреса оплаты, суммы, НДС, расписание сверки | `ProviderPaymentTests` (юнит) |
| Проверено в песочницах Payme и Click | вручную, до включения в Production |

## Definition of Done фазы 06 (бэкенд)

| Пункт | Чем подтверждается |
|---|---|
| Фото уходит в хранилище мимо API, проверяется и показывается всем без геометки | `FilesTests.An_avatar_is_checked_…` |
| Файл с чужим типом или вирусом отклоняется с понятной причиной и не показывается | `FilesTests.A_file_whose_content_lies_…` |
| Вложение видят только стороны заказа и сотрудники; один файл — одно место | `FilesTests.A_chat_attachment_…` |
| Статистика по скриншотам: только подтверждённая площадка, одна заявка, решение в журнале, уровень «по скриншотам» | `FilesTests.Screenshots_of_statistics_…` |
| Типы, размеры и роли для каждой цели; «готово» без файла — честная ошибка | `FilesTests.Uploads_are_limited_…` |
| Неприкреплённые файлы удаляются | `FilesTests.The_janitor_…` |
| Разбор форматов, очистка метаданных, протокол clamd, имена файлов | `FileTests` (юнит) |

## Definition of Done фазы 05 (фронтенд)

| Пункт | Чем подтверждается |
|---|---|
| Колокольчик показывает непрочитанные, по нажатию ведёт по ссылке и отмечает прочитанным | `notifications.test.tsx` → «колокольчик» |
| Новое уведомление из хаба появляется сразу, повтор события не удваивает счётчик | там же, `notifications.test.ts` |
| Ссылка из уведомления не уводит на чужой сайт | `notifications.test.ts` → «ссылка из уведомления» |
| Настройки каналов сохраняются; на сайте уведомления приходят всегда | `notifications.test.tsx` → «настройки уведомлений» |
| Telegram подключается одноразовой ссылкой и отключается; без бота на сервере — честное сообщение | там же |
| Журнал действий виден админу, фильтруется по действию | `notifications.test.tsx` → «журнал действий» |

## Definition of Done фазы 05 (бэкенд)

| Пункт | Чем подтверждается |
|---|---|
| Письмо уходит через outbox и RabbitMQ и переживает сбой почты, не дублируясь | `NotificationsTests.Letters_go_through_the_queue_…` |
| Новый заказ появляется в колокольчике сразу (SignalR) и отмечается прочитанным; чужие не видны | `NotificationsTests.The_bell_shows_new_orders_live_…` |
| Поток сообщений в переписке — одно уведомление, пока не прочитано | `NotificationsTests.A_burst_of_chat_messages_…` |
| Настройки отключают письма по категории, колокольчик остаётся | `NotificationsTests.Settings_turn_off_letters_…` |
| Telegram привязывается одноразовым кодом, webhook проверяет секрет, блокировка бота снимает привязку | `NotificationsTests.Telegram_is_linked_…`, `The_webhook_is_closed_…` |
| Действия сотрудников с деньгами и спорами записаны; читает только админ с 2FA; изменить нельзя | `AuditTests` |
| Повторы считаются только по отказам своей очереди | `NotificationTests.Failed_attempts_…` |

## Definition of Done фазы 04

| Пункт | Чем подтверждается |
|---|---|
| Переписку заказа видят только его участники и модератор; повтор отправки не дублирует сообщение | `TrustTests.Parties_talk_…`, `Strangers_do_not_read_the_chat_…` |
| Новое сообщение и смена статуса приходят другой стороне без обновления страницы | `TrustTests.Hub_delivers_new_messages_…` |
| Спор останавливает автоплатёж; модератор отдаёт деньги блогеру или возвращает компании, один раз | `TrustTests.Dispute_freezes_the_money_…`, `Moderator_returns_the_money_…`, `TrustDomainTests` |
| После споров сумма всех счетов — ноль | `AssertLedgerBalancedAsync` в тестах споров |
| Отзыв — только по выполненному заказу, один раз, в течение 30 дней | `TrustTests.Reviews_after_completion_…`, `TrustDomainTests.Review_only_…` |
| Рейтинг показан вместе с числом отзывов и сделок; без отзывов — пусто, а не ноль | `TrustTests.Reviews_after_completion_…` |

## Definition of Done фазы 03

| Пункт | Чем подтверждается |
|---|---|
| Деньги не появляются и не исчезают: сумма всех счетов ноль, остатки сходятся с проводками | `PaymentsTests` (в конце каждого), `LedgerTests` |
| Параллельные заказы не тратят больше баланса | `PaymentsTests.Parallel_orders_never_spend_more_than_the_balance` |
| Повтор запроса и повтор подтверждения пополнения не списывают и не зачисляют дважды | `PaymentsTests.Same_request_id_…`, `Top_up_is_credited_once_…` |
| Деньги блогеру — только после поста: подтверждение компании или истечение срока проверки | `PaymentsTests.Order_money_goes_…`, `Unconfirmed_post_is_paid_automatically_…` |
| Отказ, отмена, молчание блогера возвращают деньги компании | `PaymentsTests.Decline_cancel_and_silence_return_the_money` |
| Чужой заказ не виден и не меняется; роли разделены | `PaymentsTests.Strangers_do_not_see_or_touch_an_order` |
| Реквизиты выплат зашифрованы и не видны блогеру целиком; выплату отмечает сотрудник с 2FA | `PaymentsTests.Payouts_take_money_…` |
| Тестовый провайдер запрещён в Production | проверка `Payments:Provider` при старте |

## Definition of Done фазы 02

| Пункт | Чем подтверждается |
|---|---|
| Один блогер — одна строка, с ценой выбранного формата и ближайшей свободной датой | `CatalogTests.One_row_per_blogger_…` |
| Фильтры по охвату, подписчикам, цене, городу, датам, поиск по части имени аккаунта | `CatalogTests.Filters_narrow_the_list` |
| Подтверждённые аккаунты выше в выдаче по умолчанию | `CatalogTests.Recommended_order_puts_confirmed_accounts_first_…` |
| Неверные фильтры — 400 с ошибками по полям, а не пустой список | `CatalogTests.Invalid_filters_get_400_…`, `CatalogFilterTests` |
| Кэш сбрасывается сразу после изменения цены; без Redis каталог работает | `CatalogCacheTests` |
| Код подтверждения владения не попадает в каталог | `CatalogTests.One_row_per_blogger_…` |
| Каталог открыт без входа, но с лимитом запросов на IP | `RateLimits:Catalog` |

## Definition of Done фазы 01б

| Пункт | Чем подтверждается |
|---|---|
| Блогер A не может изменить прайс или даты блогера B (на каждый эндпоинт) | `BloggerProfileTests.Blogger_cannot_change_another_bloggers_channel_prices_or_dates` |
| Профиль без подтверждённого аккаунта помечен (`hasVerifiedChannel = false`) | `BloggerProfileTests.Blogger_fills_profile_…`, `Moderator_confirms_ownership_…` |
| Один аккаунт площадки подтверждается только у одного блогера | `BloggerProfileTests.Moderator_confirms_ownership_…` |
| Прайс хранится как `Money`, свободные даты — интервалы без пересечений | `BloggerProfileTests.Calendar_rejects_…`, `ProfileDomainTests` |
| Форматы на площадке, где реклама запрещена на рынке, не продаются | `BloggerProfileTests.Formats_on_a_blocked_platform_are_not_sold` |
| Поля проверки во входящем запросе игнорируются | `BloggerProfileTests.Verification_fields_in_the_request_are_ignored` |
| Устаревшая версия профиля даёт 409, а не перезапись | `BloggerProfileTests.Stale_version_gets_409_…` |
| Смена почты — с паролем и только после ссылки на новый адрес | `CompanyAndAccountTests.Email_changes_only_after_…` |

Экраны (шаг 6): кабинет блогера `/blogger` (анкета, площадки с кодом владения, цены, календарь),
публичный профиль `/bloggers/:id`, кабинет компании `/company`, очередь модерации `/admin`,
смена почты в «Безопасности» и страница `/confirm-email-change`. Как устроено — `docs/adr/0010-profile-screens.md`.

Как устроено на бэке — `docs/adr/0009-profiles.md`. Подтверждение аккаунтов блогеров — вручную модератором:
`GET /api/moderation/ownership`, затем `approve` или `reject` с причиной.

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
  PromoBirzha.Application    контракты сценариев и DTO (IAuthService, запросы, ответы, валидация)
  PromoBirzha.Infrastructure EF Core, вход (JWT, хэши, 2FA), письма, проверки здоровья, маскирование логов
  PromoBirzha.Api            HTTP-эндпоинты, cookie, CSRF, лимиты, CORS, ProblemDetails, OpenAPI
tests/
  PromoBirzha.UnitTests
  PromoBirzha.Api.IntegrationTests
docs/adr/                    решения и отвергнутые варианты
openapi/v1.json              контракт для фронтенда
```

## Конфигурация в проде

Никаких секретов в файлах. Только переменные окружения:
`ConnectionStrings__Postgres`, `ConnectionStrings__Redis`, `Infrastructure__RabbitMqUri`, `Infrastructure__MinioEndpoint`, `ASPNETCORE_ENVIRONMENT=Production`,
`Auth__SigningKey` (base64 от 32 байт, например `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(64))`),
`Auth__FrontendBaseUrl`, `Telegram__Mode=Webhook`, `Telegram__BotToken`, `Telegram__BotUsername`, `Telegram__WebhookSecret` (от 32 символов), `Storage__AccessKey`, `Storage__SecretKey`, `Storage__PublicUrl`, `Antivirus__Host`, `Email__SmtpHost`, `Email__SmtpPort`, `Email__EnableSsl=true`, `Email__UserName`, `Email__Password`, `Cors__AllowedOrigins__0`,
`Payments__Methods__0=Payme`, `Payments__Methods__1=Click`, `Payme__MerchantId`, `Payme__Key`, `Payme__Test=false`,
`Click__ServiceId`, `Click__MerchantId`, `Click__MerchantUserId`, `Click__SecretKey`,
`Fiscal__Enabled=true`, `Fiscal__Ikpu`, `Fiscal__PackageCode`, `Fiscal__VatPercent`, `Fiscal__Units`, `Fiscal__Tin` (от бухгалтера).
Без `Auth__SigningKey` API в Production не стартует. Локально ключ не нужен: он создаётся при старте.
В Production `/openapi/v1.json` не публикуется.
