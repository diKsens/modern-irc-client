using System.Net;

namespace IrcClient.Core;

// Ein Upload darf dauern, aber nicht stehen bleiben.
public sealed partial class Uploader
{
    /// <summary>Die Anfrage samt der Frist, die mit jedem abgeschickten Stück neu beginnt.</summary>
    private sealed class Watch : IDisposable
    {
        private readonly CancellationTokenSource _source;
        private readonly TimeSpan _limit;

        public Watch(HttpRequestMessage request, TimeSpan limit, CancellationToken ct)
        {
            _source = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _limit = limit;
            if (request.Content is { } content) request.Content = new WatchedContent(content, this);
            IsSent = request.Content is null;
            Alive();
        }

        public CancellationToken Token => _source.Token;
        /// <summary>Ob alles abgeschickt ist und nur noch die Antwort fehlt.</summary>
        public bool IsSent { get; set; }
        public void Alive() => _source.CancelAfter(_limit);
        public void Dispose() => _source.Dispose();
    }

    private sealed class WatchedContent : HttpContent
    {
        private readonly HttpContent _inner;
        private readonly Watch _watch;

        public WatchedContent(HttpContent inner, Watch watch)
        {
            (_inner, _watch) = (inner, watch);
            foreach (var (name, values) in inner.Headers.NonValidated) Headers.TryAddWithoutValidation(name, (IEnumerable<string>)values);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, default);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            using var watched = new WatchedStream(stream, _watch);
            await _inner.CopyToAsync(watched, context, ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
            _watch.IsSent = true;
            _watch.Alive();
        }

        protected override bool TryComputeLength(out long length)
        {
            var known = _inner.Headers.ContentLength;
            length = known ?? 0;
            return known is not null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Schreibt in kleinen Stücken, damit sich der Fortschritt zeigt. Den Zielstrom schließt er nicht.</summary>
    private sealed class WatchedStream(Stream target, Watch watch) : Stream
    {
        private const int Piece = 16 * 1024;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            while (buffer.Length > 0)
            {
                var piece = buffer[..Math.Min(Piece, buffer.Length)];
                await target.WriteAsync(piece, ct).ConfigureAwait(false);
                watch.Alive();
                buffer = buffer[piece.Length..];
            }
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken ct) => WriteAsync(buffer.AsMemory(offset, count), ct).AsTask();
        public override void Write(byte[] buffer, int offset, int count) => target.Write(buffer, offset, count);
        public override void Flush() => target.Flush();
        public override Task FlushAsync(CancellationToken ct) => target.FlushAsync(ct);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
