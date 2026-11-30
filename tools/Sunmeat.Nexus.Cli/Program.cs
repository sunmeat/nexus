using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Sunmeat.Nexus;
using Sunmeat.Nexus.GraphQL;
using Sunmeat.Nexus.OpenApi;
using Sunmeat.Nexus.Reports;
using Sunmeat.Nexus.Sse;
using Sunmeat.Nexus.WebSockets;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cancellation.Cancel();
};

var uk = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "uk";
var arguments = args.ToList();
if (arguments.Remove("--uk"))
    uk = true;
var token = cancellation.Token;

try
{
    if (arguments.Count == 0 || arguments[0] is "help" or "--help")
    {
        Console.WriteLine(uk ? "Використання" : "Usage");
        Console.WriteLine("""
            sunmeat-nexus get|head|inspect URL
            sunmeat-nexus post URL --json FILE
            sunmeat-nexus download URL --output FILE [--resume]
            sunmeat-nexus upload URL --file FILE
            sunmeat-nexus sse|websocket URL
            sunmeat-nexus graphql URL --query FILE
            sunmeat-nexus generate OPENAPI.json --output FILE
            sunmeat-nexus report URL --output FILE
            sunmeat-nexus demo | --version
            --uk    --dry-run
            """);
        return 0;
    }

    var command = arguments[0];
    if (command == "--version")
    {
        Console.WriteLine("1.0.0");
        return 0;
    }

    using var client = new NexusClient();
    if (command == "demo")
    {
        await RunPlaygroundAsync(client, uk, token);
        return 0;
    }

    if (arguments.Count < 2 || arguments[1].StartsWith("--", StringComparison.Ordinal))
        throw new ArgumentException();
    var input = arguments[1];
    var dryRun = arguments.Remove("--dry-run");
    var optionNames = command switch
    {
        "post" => new[] { "--json" },
        "download" => new[] { "--output", "--resume" },
        "upload" => new[] { "--file" },
        "graphql" => new[] { "--query" },
        "generate" or "report" => new[] { "--output" },
        _ => Array.Empty<string>()
    };
    var options = new Dictionary<string, string>(StringComparer.Ordinal);
    for (var i = 2; i < arguments.Count; i++)
    {
        var flag = arguments[i];
        if (!optionNames.Contains(flag))
            throw new ArgumentException();
        var value = flag == "--resume" ? "" : ++i < arguments.Count ? arguments[i] : throw new ArgumentException();
        if (!options.TryAdd(flag, value))
            throw new ArgumentException();
    }

    string Option(string name) => options.TryGetValue(name, out var value) && value.Length > 0
        ? value : throw new ArgumentException();

    if (dryRun)
    {
        if (command is not ("get" or "head" or "inspect" or "post" or "download" or "upload" or
            "sse" or "websocket" or "graphql" or "report"))
            throw new ArgumentException();
        var scheme = new Uri(input, UriKind.Absolute).Scheme;
        if (command == "websocket" ? scheme is not ("ws" or "wss") : scheme is not ("http" or "https"))
            throw new ArgumentException();
        Console.WriteLine(uk ? "Мережевий запит не виконано." : "No network request was sent.");
        return 0;
    }

    switch (command)
    {
        case "get":
            Console.WriteLine(await client.Request(input).ReadStringAsync(token));
            break;
        case "head":
        case "inspect":
            var started = Stopwatch.GetTimestamp();
            using (var response = await client.Request(input)
                .Method(command == "head" ? HttpMethod.Head : HttpMethod.Get).SendAsync(token))
            {
                Console.WriteLine($"HTTP/{response.Version} {(int)response.StatusCode}");
                if (command == "inspect")
                    Console.WriteLine($"{Stopwatch.GetElapsedTime(started).TotalMilliseconds:0.##} ms");
                return response.IsSuccessStatusCode ? 0 : 1;
            }
        case "post":
            using (var json = JsonDocument.Parse(await ReadInputAsync(Option("--json"), token)))
            using (var response = await client.Request(input).Method(HttpMethod.Post).Json(json.RootElement).SendAsync(token))
            {
                Console.WriteLine((int)response.StatusCode);
                return response.IsSuccessStatusCode ? 0 : 1;
            }
        case "download":
            if (options.ContainsKey("--resume"))
                await Nexus.DownloadResumableAsync(new Uri(input), Option("--output"), cancellationToken: token);
            else
                await Nexus.DownloadAsync(input, Option("--output"), cancellationToken: token);
            break;
        case "upload":
            await Nexus.UploadAsync(input, Option("--file"), cancellationToken: token);
            break;
        case "generate":
            var source = OpenApiClientGenerator.Generate(await ReadInputAsync(input, token));
            await WriteNewAsync(Option("--output"), source, token);
            break;
        case "sse":
            await foreach (var item in new NexusSse(client).ConnectAsync(input, cancellationToken: token))
                Console.WriteLine(item.Data);
            break;
        case "websocket":
            await using (var socket = await NexusWebSocket.ConnectAsync(new Uri(input), cancellationToken: token))
            {
                await foreach (var message in socket.ReadAllAsync(token))
                    Console.WriteLine(message.Type == System.Net.WebSockets.WebSocketMessageType.Text
                        ? message.Text : Convert.ToBase64String(message.Bytes));
                await socket.CloseAsync(token);
            }
            break;
        case "graphql":
            var query = await ReadInputAsync(Option("--query"), token);
            var result = await new NexusGraphQl(client, input).ExecuteAsync<JsonElement>(query, cancellationToken: token);
            Console.WriteLine(JsonSerializer.Serialize(result, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            return result.HasErrors ? 1 : 0;
        case "report":
            var start = Stopwatch.GetTimestamp();
            using (var response = await client.Request(input).Method(HttpMethod.Head).SendAsync(token))
            {
                var report = NexusHtmlReport.Render([new("HEAD", (int)response.StatusCode, Stopwatch.GetElapsedTime(start))], uk);
                await WriteNewAsync(Option("--output"), report, token);
                return response.IsSuccessStatusCode ? 0 : 1;
            }
        default:
            throw new ArgumentException();
    }

    return 0;
}
catch (OperationCanceledException) when (token.IsCancellationRequested)
{
    return 130;
}
catch (ArgumentException)
{
    Console.Error.WriteLine(uk ? "Некоректні аргументи. Див. --help." : "Invalid arguments. See --help.");
    return 2;
}
catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or
    JsonException or OperationCanceledException or System.Net.WebSockets.WebSocketException or InvalidOperationException or
    UnauthorizedAccessException or FormatException)
{
    Console.Error.WriteLine(uk ? "Не вдалося виконати операцію." : "The operation failed.");
    return 1;
}

static async Task<string> ReadInputAsync(string path, CancellationToken cancellationToken)
{
    await using var file = File.OpenRead(path);
    if (file.Length > 2 * 1024 * 1024)
        throw new InvalidDataException("The input file exceeds the configured size limit.");
    using var reader = new StreamReader(file, Encoding.UTF8);
    var text = new char[2 * 1024 * 1024 + 1];
    var length = await reader.ReadBlockAsync(text.AsMemory(), cancellationToken);
    if (length == text.Length)
        throw new InvalidDataException("The input file exceeds the configured size limit.");
    return new string(text, 0, length);
}

static async Task WriteNewAsync(string path, string text, CancellationToken cancellationToken)
{
    await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
    await using var writer = new StreamWriter(file, Encoding.UTF8);
    await writer.WriteAsync(text.AsMemory(), cancellationToken);
}

static async Task RunPlaygroundAsync(NexusClient client, bool ukrainian, CancellationToken cancellationToken)
{
    const string endpoint = "http://127.0.0.1:5078";
    Console.WriteLine("SUNMEAT.NEXUS");
    while (true)
    {
        Console.WriteLine(ukrainian
            ? "1. Користувачі   2. Активні користувачі   3. Попередній перегляд   4. SSE   5. GraphQL   0. Вихід"
            : "1. Users   2. Active users   3. Request preview   4. SSE   5. GraphQL   0. Exit");
        switch (await Console.In.ReadLineAsync(cancellationToken))
        {
            case "1":
                Console.WriteLine(await client.Request(endpoint + "/users").ReadStringAsync(cancellationToken));
                break;
            case "2":
                Console.WriteLine(await client.Request(endpoint + "/users").Query("active", true)
                    .ReadStringAsync(cancellationToken));
                break;
            case "3":
                Console.WriteLine(client.Request(endpoint + "/users").Query("active", true).Preview());
                break;
            case "4":
                await foreach (var item in new NexusSse(client).ConnectAsync(endpoint + "/events",
                    cancellationToken: cancellationToken))
                    Console.WriteLine(item.Data);
                break;
            case "5":
                var result = await new NexusGraphQl(client, endpoint + "/graphql-fixture")
                    .ExecuteAsync<JsonElement>("{ name }", cancellationToken: cancellationToken);
                Console.WriteLine(result.Data.GetProperty("name").GetString());
                break;
            case "0":
            case null:
                return;
            default:
                Console.WriteLine(ukrainian ? "Виберіть пункт меню." : "Choose a menu option.");
                break;
        }
    }
}
