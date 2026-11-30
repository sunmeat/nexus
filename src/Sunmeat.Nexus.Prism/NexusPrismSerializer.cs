using System.Net.Http.Headers;
using Sunmeat.Prism;
using PrismCodec = Sunmeat.Prism.Prism;

namespace Sunmeat.Nexus.Prism;

public sealed class NexusPrismSerializer : INexusSerializer
{
    private readonly PrismFormat _format;
    private readonly PrismOptions? _options;
    private readonly string _mediaType;

    public NexusPrismSerializer(PrismFormat format, PrismOptions? options = null)
    {
        _format = format;
        _options = options;
        _mediaType = format switch
        {
            PrismFormat.Json => "application/json",
            PrismFormat.Xml => "application/xml",
            PrismFormat.Yaml => "application/yaml",
            PrismFormat.Toml => "application/toml",
            PrismFormat.Cbor => "application/cbor",
            PrismFormat.Binary => "application/octet-stream",
            _ => throw new ArgumentOutOfRangeException(nameof(format))
        };
    }

    public string MediaType => _mediaType;

    public HttpContent Serialize<T>(T value) =>
        new ByteArrayContent(PrismCodec.Serialize(value, _format, _options))
        {
            Headers = { ContentType = new MediaTypeHeaderValue(_mediaType) }
        };

    public ValueTask<T?> DeserializeAsync<T>(ReadOnlyMemory<byte> body, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<T?>(PrismCodec.Deserialize<T>(body.Span, _format, _options));
    }
}
