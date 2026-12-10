using System;
using System.IO;

namespace GenomeWorldEditor.Dx11.Formats.Pak
{
    /// <summary>Read-only concatenated view over split PAK volumes (.p00,.p01,... or .pak.0...)</summary>
    public sealed class MultiFileStream : Stream
    {
        private readonly FileStream[] _parts;
        private readonly long[] _starts;
        private readonly long _length;
        private long _pos;

        public MultiFileStream(string[] paths)
        {
            _parts = new FileStream[paths.Length];
            _starts = new long[paths.Length];
            long off = 0;
            for (int i = 0; i < paths.Length; i++)
            {
                _parts[i] = File.OpenRead(paths[i]);
                _starts[i] = off;
                off += _parts[i].Length;
            }
            _length = off;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;
        public override long Position { get => _pos; set => Seek(value, SeekOrigin.Begin); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= _length) return 0;
            if (count > _length - _pos) count = (int)(_length - _pos);
            int total = 0;
            while (count > 0)
            {
                int idx = FindPart(_pos);
                var part = _parts[idx];
                long local = _pos - _starts[idx];
                part.Seek(local, SeekOrigin.Begin);
                int can = (int)Math.Min(count, part.Length - local);
                int n = part.Read(buffer, offset, can);
                if (n <= 0) break;
                _pos += n; offset += n; count -= n; total += n;
            }
            return total;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long np = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, SeekOrigin.End => _length + offset, _ => offset };
            if (np < 0) np = 0;
            _pos = np;
            return _pos;
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private int FindPart(long pos)
        {
            for (int i = _parts.Length - 1; i >= 0; i--) if (pos >= _starts[i]) return i;
            return 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (var p in _parts) p.Dispose();
            base.Dispose(disposing);
        }
    }
}
