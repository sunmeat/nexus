![Логотип Sunmeat.Nexus](https://raw.githubusercontent.com/sunmeat/nexus/main/docs/nexus.png?v=678bc59)

# Sunmeat.Nexus

**Connect anything. Simplify everything.**

[![NuGet](https://img.shields.io/nuget/v/Sunmeat.Nexus)](https://www.nuget.org/packages/Sunmeat.Nexus)
[![CI](https://github.com/sunmeat/nexus/actions/workflows/ci.yml/badge.svg)](https://github.com/sunmeat/nexus/actions/workflows/ci.yml)
[![MIT](https://img.shields.io/badge/license-MIT-blue)](https://github.com/sunmeat/nexus/blob/main/LICENSE)

[English](https://github.com/sunmeat/nexus/blob/main/README.md)

## Встановлення та приклад

Пакет орієнтований на .NET 8, 9, 10 та 11. Команда встановлення застосовується після публікації пакета.

```sh
dotnet add package Sunmeat.Nexus --version 1.0.0
```

Запустіть локальний демонстраційний API в окремому терміналі.

```sh
dotnet run --project examples/LocalApi
```

```csharp
using Sunmeat.Nexus;

var users = await Nexus.GetAsync<User[]>("http://127.0.0.1:5078/users");

using var client = new NexusClient(new Uri("http://127.0.0.1:5078/"));
var activeUsers = await client.Request("users")
    .Query("active", true)
    .Timeout(TimeSpan.FromSeconds(10))
    .Retry(2)
    .GetAsync<User[]>();

Console.WriteLine($"{users.Length} users, {activeUsers.Length} active.");
await client.Request("files/example.txt").DownloadAsync("example.txt", overwrite: true);

internal sealed record User(string Name, bool Active);
```

## HTTP API

`Nexus.Request` та `NexusClient.Request` створюють окремий змінюваний
конструктор для кожної операції. Повторно використовуйте клієнт. Для кожного
паралельного запиту створюйте власний конструктор.

- GET, POST, PUT, PATCH, DELETE, HEAD, OPTIONS та довільні методи через `Method`.
- JSON, текст, форми, multipart та власний `INexusSerializer`.
- Bearer, Basic і ключ API у заголовку.
- `ReadAsync<T>`, `ReadStringAsync` і `ReadBytesAsync` обмежують буфер.
- `SendAsync` повертає відповідь, яку повинен звільнити викликач. Тайм-аут
  охоплює отримання заголовків, а читання тіла контролює викликач.
- `CopyToAsync` і `DownloadAsync` передають дані потоком і повідомляють
  кількість байтів. Завантаження замінює файл лише після повної передачі.
- `StreamJsonLinesAsync<T>` читає NDJSON по одному запису та обмежує його розмір.
- `Retry` обмежено п’ятьма повторами для GET, HEAD та OPTIONS без тіла.
- `PaginateAsync` обмежує кількість сторінок та виявляє повторені URL.
  Функція завантаження сторінки відповідає за перевірку джерела наступного URL.
- Стандартний транспорт використовує перевірку TLS, пул з’єднань і вимикає
  автоматичні перенаправлення. Переданий `HttpClient` використовує власні параметри.
- HTTP/1.1, HTTP/2 та HTTP/3 задаються через `HttpVersion`. Доступність
  залежить від платформи, транспорту та сервера.


## Кеш та інтеграція

`NexusPublicCache` — кеш у пам’яті для неавторизованих HTTPS GET-запитів
без рядка запиту. Він зберігає явно публічні відповіді зі строком свіжості та
пропускає відповіді з Vary або Set-Cookie. Запис обмежено 256 КіБ і п’ятьма
хвилинами свіжості. Для умовних запитів використовуйте `IfNoneMatch` або
`IfModifiedSince` разом із `SendAsync`.

`NexusRateLimitHandler` відхиляє надмірні запити без черги.
`NexusDiagnosticsHandler` повідомляє статус і тривалість. Реєструйте їх
через `IHttpClientFactory`, який також приймає власні обробники.
`NexusFakeHandler` дає змогу тестувати без мережі.
`Nexus.ForEachAsync` обмежує кількість одночасних операцій.

[Локальний приклад ASP.NET Core](https://github.com/sunmeat/nexus/tree/main/examples/LocalApi)

## Що входить до пакета

Один пакет `Sunmeat.Nexus` містить HTTP API, WebSockets, SSE, OAuth 2.0, GraphQL,
генерацію клієнтів із JSON OpenAPI, генератор C# для `[NexusGet]`, HTML-звіти,
адаптери Prism, Pulse і Vault та circuit breaker на Polly. NuGet автоматично
встановлює залежності цих адаптерів. CLI запускається з репозиторію.

[API модулів, CLI та сумісність](https://github.com/sunmeat/nexus/blob/main/docs/uk/modules.md)

## Збірка пакета

Встановіть SDK .NET 11, який підтримує `net11.0`, і виконайте в корені репозиторію:

```sh
dotnet pack src/Sunmeat.Nexus/Sunmeat.Nexus.csproj -c Release -o artifacts
```

Файл бібліотеки — `artifacts/Sunmeat.Nexus.1.0.0.nupkg`. Поруч створюється
`Sunmeat.Nexus.1.0.0.snupkg` із символами для налагодження.

## Екосистема Sunmeat

[Prism](https://github.com/sunmeat/prism) · [Pulse](https://github.com/sunmeat/pulse) · [Vault](https://github.com/sunmeat/vault) · [Guard](https://github.com/sunmeat/guard) · [Diff](https://github.com/sunmeat/diff) · [Morph](https://github.com/sunmeat/morph) · [Forge](https://github.com/sunmeat/forge) · [Lens](https://github.com/sunmeat/lens) · [Signal](https://github.com/sunmeat/signal)

[Архітектура та огляд бібліотек](https://github.com/sunmeat/nexus/blob/main/docs/uk/architecture.md)

## ❤️ Підтримайте проєкт

[![Підтримати розробку](https://img.shields.io/badge/Support_development-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)
[![Patreon](https://img.shields.io/badge/Patreon-000000?style=for-the-badge&logo=patreon&logoColor=white)](https://www.patreon.com/sunmeat)
[![Monobank](https://img.shields.io/badge/Monobank-181717?style=for-the-badge)](https://send.monobank.ua/2YRyvEGWAn)
[![Star on GitHub](https://img.shields.io/badge/Star_on_GitHub-181717?style=for-the-badge&logo=github)](https://github.com/sunmeat/nexus)
[![sunmeat.dev](https://img.shields.io/badge/sunmeat.dev-512BD4?style=for-the-badge)](https://sunmeat.dev/)

Copyright © 2026 Oleksandr Zahoruiko · [sunmeat.dev](https://sunmeat.dev/)
