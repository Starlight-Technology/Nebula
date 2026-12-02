using System.Net;

using Nebula.Core.Autonomy;

namespace Nebula.Services.Autonomy;

public sealed class NetworkUsageHandler : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (!NetworkUsageTracking.IsActive)
        {
            return await base.SendAsync(request, cancellationToken);
        }

        NetworkUsageTracking.Record(await MeasureRequestContentAsync(request, cancellationToken));

        var response = await base.SendAsync(request, cancellationToken);
        if (response.Content is not null)
        {
            response.Content = new CountingContent(response.Content);
        }

        return response;
    }

    private static async Task<long> MeasureRequestContentAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (request.Content is null)
        {
            return 0;
        }

        if (request.Content.Headers.ContentLength is long declared)
        {
            return declared;
        }

        var buffer = await request.Content.ReadAsByteArrayAsync(cancellationToken);
        var headers = request.Content.Headers
            .Where(header => !header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            .ToList();
        var replacement = new ByteArrayContent(buffer);
        foreach (var header in headers)
        {
            replacement.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        request.Content.Dispose();
        request.Content = replacement;
        return buffer.LongLength;
    }

    private sealed class CountingContent : HttpContent
    {
        private readonly HttpContent inner;

        public CountingContent(HttpContent inner)
        {
            this.inner = inner;
            foreach (var header in inner.Headers)
            {
                Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context)
        {
            var counting = new CountingStream(stream);
            await inner.CopyToAsync(counting).ConfigureAwait(false);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = inner.Headers.ContentLength ?? 0;
            return inner.Headers.ContentLength.HasValue;
        }

        protected override async Task<Stream> CreateContentReadStreamAsync()
        {
            var stream = await inner.ReadAsStreamAsync().ConfigureAwait(false);
            return new CountingStream(stream);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }

    private sealed class CountingStream : Stream
    {
        private readonly Stream inner;

        public CountingStream(Stream inner) => this.inner = inner;

        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = inner.Read(buffer, offset, count);
            NetworkUsageTracking.Record(read);
            return read;
        }

        public override int Read(Span<byte> buffer)
        {
            var read = inner.Read(buffer);
            NetworkUsageTracking.Record(read);
            return read;
        }

        public override async Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            var read = await inner.ReadAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
            NetworkUsageTracking.Record(read);
            return read;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            NetworkUsageTracking.Record(read);
            return read;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            inner.Write(buffer, offset, count);
            NetworkUsageTracking.Record(count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            inner.Write(buffer);
            NetworkUsageTracking.Record(buffer.Length);
        }

        public override async Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken)
        {
            await inner.WriteAsync(buffer, offset, count, cancellationToken).ConfigureAwait(false);
            NetworkUsageTracking.Record(count);
        }

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await inner.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            NetworkUsageTracking.Record(buffer.Length);
        }

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) =>
            inner.FlushAsync(cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
