using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Sunmeat.Nexus.OAuth;

public interface IOAuthTokenProvider
{
    Task<string> GetTokenAsync(CancellationToken cancellationToken = default);
}

public sealed class OAuthTokenProvider : IOAuthTokenProvider
{
    private readonly NexusClient _client;
    private readonly Uri _endpoint;
    private readonly string _clientId;
    private readonly string? _secret;
    private readonly string? _scope;
    private readonly SemaphoreSlim _gate = new(1);
    private string? _refreshToken;
    private bool _authorizationCodeSession;
    private string? _token;
    private DateTimeOffset _expires;

    public OAuthTokenProvider(NexusClient client, Uri endpoint, string clientId, string? secret = null, string? scope = null)
    {
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme != "https" || endpoint.UserInfo.Length != 0 ||
            endpoint.Fragment.Length != 0)
            throw new ArgumentException("Use an HTTPS token endpoint without user information or a fragment.", nameof(endpoint));
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        _client = client;
        _endpoint = endpoint;
        _clientId = clientId;
        _secret = secret;
        _scope = scope;
    }

    public async Task<string> GetTokenAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_token is not null && DateTimeOffset.UtcNow < _expires)
                return _token;

            var fields = new Dictionary<string, string>();
            if (_refreshToken is not null)
            {
                fields["grant_type"] = "refresh_token";
                fields["refresh_token"] = _refreshToken;
            }
            else
            {
                fields["grant_type"] = "client_credentials";
                if (_authorizationCodeSession)
                    throw new InvalidOperationException("Authorize the user again to renew the expired token.");
                if (_secret is null)
                    throw new InvalidOperationException("Exchange an authorization code before requesting a token.");
                if (_scope is not null)
                    fields["scope"] = _scope;
            }
            return await ExchangeAsync(fields, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<string> ExchangeAuthorizationCodeAsync(string code, Uri redirectUri, string verifier,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        _ = CreateCodeChallenge(verifier);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var token = await ExchangeAsync(new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = redirectUri.AbsoluteUri,
                ["code_verifier"] = verifier
            }, cancellationToken, replaceRefreshToken: true).ConfigureAwait(false);
            _authorizationCodeSession = true;
            return token;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static string CreateCodeVerifier() => Base64Url(RandomNumberGenerator.GetBytes(32));

    public static string CreateCodeChallenge(string verifier)
    {
        if (verifier is null || verifier.Length is < 43 or > 128 ||
            verifier.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.' or '~')))
            throw new ArgumentException("Invalid PKCE code verifier.", nameof(verifier));
        return Base64Url(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier)));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private async Task<string> ExchangeAsync(Dictionary<string, string> fields, CancellationToken cancellationToken,
        bool replaceRefreshToken = false)
    {
        var request = _client.Request(_endpoint.AbsoluteUri).Method(HttpMethod.Post);
        if (_secret is not null)
            request.BasicAuth(System.Net.WebUtility.UrlEncode(_clientId), System.Net.WebUtility.UrlEncode(_secret));
        else
            fields["client_id"] = _clientId;

        var started = DateTimeOffset.UtcNow;
        var response = await request.Form(fields).ReadAsync<TokenResponse>(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(response.AccessToken) ||
            !string.Equals(response.TokenType, "Bearer", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The endpoint did not return a bearer token.");

        if (response.RefreshToken is not null || replaceRefreshToken)
            _refreshToken = response.RefreshToken;
        _token = response.AccessToken;
        var lifetime = Math.Clamp(response.ExpiresIn, 0, 86400);
        _expires = started.AddSeconds(lifetime - Math.Min(30, lifetime / 10));
        return _token;
    }

    public sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string AccessToken,
        [property: JsonPropertyName("token_type")] string TokenType,
        [property: JsonPropertyName("expires_in")] long ExpiresIn,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken);
}

public sealed class OAuthBearerHandler(IOAuthTokenProvider provider, Uri audienceOrigin) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is not { Scheme: "https" } target || audienceOrigin.Scheme != "https" ||
            !target.IdnHost.Equals(audienceOrigin.IdnHost, StringComparison.OrdinalIgnoreCase) ||
            target.Port != audienceOrigin.Port || target.UserInfo.Length != 0)
            throw new InvalidOperationException("The request origin does not match the configured OAuth audience.");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            await provider.GetTokenAsync(cancellationToken).ConfigureAwait(false));
        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
