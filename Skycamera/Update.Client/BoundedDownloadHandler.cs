using System.Net;
using System.Net.Http;
namespace SkyCamera.Update.Client;

// Bound the OSS executor's stream as well as its advertised Content-Length.
internal sealed class BoundedDownloadHandler(HttpClient client, long limit) : HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        using var forwarded = new HttpRequestMessage(HttpMethod.Get, request.RequestUri);
        var response = await client.SendAsync(forwarded, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.Content.Headers.ContentLength > limit)
        { response.Dispose(); throw new InvalidDataException("下载体积超过文件清单。"); }
        response.Content = new BoundedContent(response.Content, limit);
        return response;
    }
    private sealed class BoundedContent : HttpContent
    {
        private readonly HttpContent _inner;
        private readonly long _limit;
        public BoundedContent(HttpContent inner, long limit)
        { _inner = inner; _limit = limit; foreach (var header in inner.Headers) Headers.TryAddWithoutValidation(header.Key, header.Value); }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override async Task<Stream> CreateContentReadStreamAsync() => new BoundedStream(await _inner.ReadAsStreamAsync().ConfigureAwait(false), _limit);
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        { using var input = await CreateContentReadStreamAsync().ConfigureAwait(false); await input.CopyToAsync(stream).ConfigureAwait(false); }
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }
    private sealed class BoundedStream(Stream inner, long limit) : Stream
    {
        private long _read;
        private int Count(int count) { _read += count; if (_read > limit) throw new InvalidDataException("下载流超过清单长度。"); return count; }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken token)
            => Count(await inner.ReadAsync(buffer.AsMemory(offset, count), token).ConfigureAwait(false));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
            => Count(await inner.ReadAsync(buffer, token).ConfigureAwait(false));
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => _read; set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
