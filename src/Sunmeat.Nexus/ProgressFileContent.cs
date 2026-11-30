using System.Net;
using System.Net.Http.Headers;

namespace Sunmeat.Nexus;

internal sealed class ProgressFileContent : HttpContent
{
    private readonly FileStream _file;
    private readonly IProgress<long> _progress;

    internal ProgressFileContent(string path, string mediaType, IProgress<long> progress)
    {
        Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
        _file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 8192,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        _progress = progress;
    }

    protected override bool TryComputeLength(out long length)
    {
        length = _file.Length;
        return true;
    }

    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context,
        CancellationToken cancellationToken)
    {
        _file.Position = 0;
        long sent = 0;
        var buffer = new byte[8192];
        int count;
        while ((count = await _file.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await stream.WriteAsync(buffer.AsMemory(0, count), cancellationToken).ConfigureAwait(false);
            sent += count;
            _progress.Report(sent);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _file.Dispose();
        base.Dispose(disposing);
    }
}
