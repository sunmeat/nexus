using System.Net;
using System.Net.Http.Headers;
using Sunmeat.Vault;

namespace Sunmeat.Nexus.Vault;

/// <summary>Provides origin-bound credentials read from an unlocked Vault secret provider.</summary>
public static class NexusVaultCredentials
{
    public static NexusClient CreateBearerClient(Uri origin, IVaultSecretProvider provider, string secretName) =>
        CreateClient(origin, new VaultCredentialHandler(origin, provider, secretName, null));

    public static NexusClient CreateApiKeyClient(Uri origin, IVaultSecretProvider provider, string secretName, string headerName) =>
        CreateClient(origin, new VaultCredentialHandler(origin, provider, secretName, headerName));

    public static async Task<string> GetRequiredSecretAsync(IVaultSecretProvider provider, string secretName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        var secret = await provider.GetAsync<string>(secretName, cancellationToken).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(secret) ? secret :
            throw new InvalidOperationException("The configured Vault credential is unavailable.");
    }

    private static NexusClient CreateClient(Uri origin, VaultCredentialHandler credentials)
    {
        credentials.InnerHandler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(10)
        };
        var http = new HttpClient(credentials)
        {
            BaseAddress = origin,
            Timeout = Timeout.InfiniteTimeSpan
        };
        return new NexusClient(http, disposeHttpClient: true);
    }
}

internal sealed class VaultCredentialHandler : DelegatingHandler
{
    private readonly Uri _origin;
    private readonly IVaultSecretProvider _provider;
    private readonly string _secretName;
    private readonly string? _header;

    internal VaultCredentialHandler(Uri origin, IVaultSecretProvider provider, string secretName, string? header)
    {
        ArgumentNullException.ThrowIfNull(origin);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretName);
        if (!origin.IsAbsoluteUri || origin.Scheme != "https" || origin.IdnHost.Length == 0 || origin.UserInfo.Length != 0 ||
            origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            throw new ArgumentException("An HTTPS origin is required.", nameof(origin));
        if (header is not null && (!header.StartsWith("X-", StringComparison.OrdinalIgnoreCase) || header.Length is < 3 or > 64 ||
            header.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-') ||
            header.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
            header.StartsWith("X-Original-", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Use a custom X- credential header.", nameof(header));

        _origin = origin;
        _provider = provider;
        _secretName = secretName;
        _header = header;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var target = request.RequestUri;
        if (target is not { IsAbsoluteUri: true, Scheme: "https" } || target.UserInfo.Length != 0 ||
            !target.IdnHost.Equals(_origin.IdnHost, StringComparison.OrdinalIgnoreCase) || target.Port != _origin.Port ||
            request.Headers.Host is not null)
            throw new InvalidOperationException("The request origin does not match the configured Vault credential.");

        var name = _header ?? "Authorization";
        if (request.Headers.Contains(name))
            throw new InvalidOperationException("The request already supplies this credential.");

        var value = await NexusVaultCredentials.GetRequiredSecretAsync(_provider, _secretName, cancellationToken)
            .ConfigureAwait(false);
        if (value.Length > 4096 || value.Any(character => character is < '!' or > '~'))
            throw new InvalidOperationException("The configured Vault credential has an invalid header value.");
        if (_header is null)
        {
            if (value.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '.' or '_' or '~' or '+' or '/' or '=')))
                throw new InvalidOperationException("The configured Vault credential is not a bearer token.");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", value);
        }
        else if (!request.Headers.TryAddWithoutValidation(_header, value))
            throw new InvalidOperationException("The configured Vault credential header could not be added.");

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
