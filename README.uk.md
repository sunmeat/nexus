![Логотип Sunmeat.Nexus](https://raw.githubusercontent.com/sunmeat/nexus/main/docs/nexus.png?v=678bc59)

# Sunmeat.Nexus

**Connect anything. Simplify everything.**

Єдиний API .NET для HTTP-запитів та взаємодії з вебсервісами.

[![NuGet](https://img.shields.io/nuget/v/Sunmeat.Nexus?label=NuGet)](https://www.nuget.org/packages/Sunmeat.Nexus)
[![CI](https://github.com/sunmeat/nexus/actions/workflows/ci.yml/badge.svg)](https://github.com/sunmeat/nexus/actions/workflows/ci.yml)
[![MIT](https://img.shields.io/badge/license-MIT-blue)](https://github.com/sunmeat/nexus/blob/main/LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8%20%7C%209%20%7C%2010%20%7C%2011-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![Підтримати розробку](https://img.shields.io/badge/Support_development-EA4AAA?logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)

[English](https://github.com/sunmeat/nexus/blob/main/README.md)

## Встановлення та приклад

Пакет орієнтований на .NET 8, 9, 10 та 11. Версія 1.0.0 доступна на NuGet.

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

Незалежні бібліотеки .NET зі спільною філософією: простий API, модульність і відкритий код.

| Бібліотека | Призначення | NuGet / Статус |
| --- | --- | --- |
| [Sunmeat.Prism](https://github.com/sunmeat/prism) | Серіалізація та перетворення форматів | [NuGet](https://www.nuget.org/packages/Sunmeat.Prism) |
| [Sunmeat.Pulse](https://github.com/sunmeat/pulse) | Структуроване логування | [NuGet](https://www.nuget.org/packages/Sunmeat.Pulse) |
| [Sunmeat.Nexus](https://github.com/sunmeat/nexus) **(цей проєкт)** | HTTP-запити та взаємодія з API | [NuGet](https://www.nuget.org/packages/Sunmeat.Nexus) |
| [Sunmeat.Lens](https://github.com/sunmeat/lens) | Аналіз коду та візуалізація архітектури | [NuGet](https://www.nuget.org/packages/Sunmeat.Lens) · [Roslyn](https://www.nuget.org/packages/Sunmeat.Lens.Roslyn) · [Raster](https://www.nuget.org/packages/Sunmeat.Lens.Raster) |
| [Sunmeat.Guard](https://github.com/sunmeat/guard) | Валідація та перевірка аргументів | [NuGet](https://www.nuget.org/packages/Sunmeat.Guard) |
| [Sunmeat.Diff](https://github.com/sunmeat/diff) | Порівняння даних і патчі | [NuGet](https://www.nuget.org/packages/Sunmeat.Diff) |
| [Sunmeat.Morph](https://github.com/sunmeat/morph) | Зіставлення та перетворення об’єктів | [NuGet](https://www.nuget.org/packages/Sunmeat.Morph) |
| [Sunmeat.Forge](https://github.com/sunmeat/forge) | Синтетичні та тестові дані | [NuGet](https://www.nuget.org/packages/Sunmeat.Forge) |
| [Sunmeat.Signal](https://github.com/sunmeat/signal) | Багатоканальні сповіщення | [NuGet](https://www.nuget.org/packages/Sunmeat.Signal) · [Extensions.DependencyInjection](https://www.nuget.org/packages/Sunmeat.Signal.Extensions.DependencyInjection) |
| [Sunmeat.Vault](https://github.com/sunmeat/vault) | Криптографія та зберігання секретів | [NuGet](https://www.nuget.org/packages/Sunmeat.Vault) |
| [Sunmeat.Portal](https://github.com/sunmeat/portal) | Файлові системи, сховища та резервні копії | [NuGet](https://www.nuget.org/packages/Sunmeat.Portal/) |
| [Sunmeat.Scribe](https://github.com/sunmeat/scribe) | Створення та обробка документів | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Scribe/1.0.0) |
| [Sunmeat.Flux](https://github.com/sunmeat/flux) | Внутрішньопроцесний Mediator, CQRS та Event Bus | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Flux/) |
| [Sunmeat.Synapse](https://github.com/sunmeat/synapse) | Єдиний API для хмарних і локальних ШІ-моделей, маршрутизація та контроль витрат | [NuGet 1.0.0](https://www.nuget.org/packages/Sunmeat.Synapse/) |

[Усі опубліковані пакети](https://www.nuget.org/profiles/sunmeat) · [Сайт екосистеми](https://sunmeat.dev/dotnet)


[Архітектура та огляд бібліотек](https://github.com/sunmeat/nexus/blob/main/docs/uk/architecture.md)

---

## ❤️ Підтримайте проєкт

[![Підтримати розробку](https://img.shields.io/badge/Support_development-EA4AAA?style=for-the-badge&logo=githubsponsors&logoColor=white)](https://sunmeat.dev/support)
[![Patreon](https://img.shields.io/badge/Patreon-000000?style=for-the-badge&logo=patreon&logoColor=white)](https://www.patreon.com/sunmeat)
[![Monobank](https://img.shields.io/badge/Monobank-181717?style=for-the-badge&logoColor=white)](https://send.monobank.ua/2YRyvEGWAn)
[![Зірка на GitHub](https://img.shields.io/badge/Star_on_GitHub-181717?style=for-the-badge&logo=github&logoColor=white)](https://github.com/sunmeat/nexus)
[![Сайт розробника](https://img.shields.io/badge/sunmeat.dev-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)](https://sunmeat.dev/)

---

**Створено з допитливістю. Відкрито для спільноти.**

Copyright © 2026 Oleksandr Zahoruiko · [sunmeat.dev](https://sunmeat.dev/)
