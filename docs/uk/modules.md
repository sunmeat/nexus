# Модулі Nexus

[English](https://github.com/sunmeat/nexus/blob/main/docs/modules.md)

Кожен додатковий NuGet-пакет має версію 1.0.0. Основний пакет працює без зовнішніх залежностей.

| Пакет або можливість | API та поведінка |
| --- | --- |
| WebSockets | `NexusWebSocket.ConnectAsync`, `SendAsync`, `SendJsonAsync`, `ReceiveAsync`, `ReadAllAsync` і `CloseAsync`. Ліміт охоплює все фрагментоване повідомлення. `ReadWithReconnectAsync` обмежує кількість спроб та може викликати спеціально налаштовану функцію підписки. |
| SSE | `NexusSse.ConnectAsync` і `ReadJsonAsync` підтримують UTF-8, багаторядкові події, ідентифікатори, затримки від сервера, тайм-аут простою й обмежені повторні підключення. Для повторного підключення задайте `MaxReconnectAttempts`. Відтворення подій залежить від сервера. |
| OAuth | `OAuthTokenProvider` підтримує client credentials, обмін коду з PKCE S256, обертання refresh token і синхронізований кеш токенів. `OAuthBearerHandler` передає токен лише налаштованому HTTPS-джерелу. Для інтерфейсу входу, обробки callback і перевірки state використовуйте перевірений клієнт ідентифікації. Вимкніть автоматичні перенаправлення в переданому транспорті. |
| GraphQL | `NexusGraphQl.ExecuteAsync<T>` підтримує запити, мутації, змінні, імена операцій, часткові дані та помилки GraphQL в успішних HTTP-відповідях. `ExecutePersistedAsync<T>` надсилає SHA-256 запиту, зареєстрованого на сервері. Помилки HTTP породжують винятки. Для підписок потрібен окремий протокол GraphQL через WebSocket. |
| OpenAPI | `OpenApiClientGenerator` і `sunmeat-nexus generate` підтримують JSON OpenAPI 3.0 та 3.1, іменовані операції, рядкові параметри, JSON-тіла, локальні посилання на об’єктні схеми й типізовані JSON-відповіді HTTP 200. Методи з префіксом `Raw_` повертають сирі відповіді. YAML, композиція схем, генерація enum і multipart та віддалені посилання виходять за межі поточної підтримки. |
| Source Generator | `Sunmeat.Nexus.Generators` генерує клієнти для невкладених інтерфейсів без параметрів типу з методами `[NexusGet]`, які приймають `CancellationToken` і повертають `Task<T>`. |
| Передача файлів | `Nexus.DownloadResumableAsync` зберігає частковий файл та ETag. Для продовження потрібні відповідний сильний ETag, коректний `Content-Range` і кодування identity. `RestartOnChange` дозволяє замінити часткові дані повною відповіддю HTTP 200. Використовуйте каталог застосунку. `UploadWithProgress` повідомляє кількість переданих байтів файлу. |
| Звіти | `NexusHtmlReport.Render` формує локалізований автономний HTML-звіт із розгортанням деталей та екрануванням назв операцій. Передавайте лише публічні назви операцій, статус і час. |

Приклад Native AOT використовує `JsonTypeInfo<T>` для JSON-запиту та відповіді.
Він публікується та запускається з вимкненим відбиттям JSON. Звичайний режим
серіалізації потребує метаданих, сумісних із середовищем виконання.

- [Приклад OpenAPI](https://github.com/sunmeat/nexus/tree/main/examples/OpenApiClient)
- [Приклад Source Generator](https://github.com/sunmeat/nexus/tree/main/examples/GeneratedClient)
- [Приклад Native AOT](https://github.com/sunmeat/nexus/tree/main/examples/NativeAot)
- [Локальна перевірка TLS і QUIC](https://github.com/sunmeat/nexus/tree/main/examples/TransportVerification)

## CLI та Playground

Зберіть рішення. В окремому терміналі запустіть локальний демонстраційний API
командою `dotnet run --project examples/LocalApi`.

```sh
dotnet run --project tools/Sunmeat.Nexus.Cli -- --help
dotnet run --project tools/Sunmeat.Nexus.Cli -- demo --uk
```

Консольний Playground використовує локальний API для GET, фільтрів, SSE та
тестової відповіді у форматі GraphQL. CLI підтримує англійські й українські
підказки, попередній перегляд через `--dry-run` і скасування через Ctrl+C.
Коди виходу — 0 для успіху, 1 для помилки операції, 2 для некоректних аргументів
і 130 для скасування.

## Інтеграції Sunmeat

Серіалізатор Prism підтримує JSON, XML, YAML, TOML, CBOR і Prism Binary.
Вибирайте медіатип відповідно до формату сервера. Обробник Pulse повідомляє
статус і тривалість без передавання мережевих метаданих або тіл. Приклад також
використовує Guard для перевірки, Forge для тестових даних, Morph для зіставлення
DTO, Diff для порівняння і Lens для аналізу моделей API. Для прямої інтеграції
Vault і Signal потрібні доступні API або пакети цих проєктів.

[Готовий до запуску приклад](https://github.com/sunmeat/nexus/tree/main/examples/Ecosystem)
