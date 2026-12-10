using System;
using System.IO;

namespace GenomeWorldEditor.Dx11.Formats.Mesh
{
    /// <summary>Pure-data ._ximg parser. Extracts embedded DDS/texture payload.</summary>
    public sealed class XimgData
    {
        public int DataOffset;
        public int DataLength;
        public byte[] Payload = Array.Empty<byte>();
    }

    public static class XimgParser
    {
        public static XimgData Parse(byte[] data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            if (data.Length < 24) throw new InvalidDataException("ximg too small");
            int dataOffset = BitConverter.ToInt32(data, 16);
            int dataLength = BitConverter.ToInt32(data, 20);
            if (dataOffset < 0 || dataLength < 0 || dataOffset + dataLength > data.Length)
                throw new InvalidDataException($"ximg invalid data range off={dataOffset} len={dataLength} size={data.Length}");
            var res = new XimgData { DataOffset = dataOffset, DataLength = dataLength, Payload = new byte[dataLength] };
            Buffer.BlockCopy(data, dataOffset, res.Payload, 0, dataLength);
            return res;
        }

        public static XimgData Parse(string path) => Parse(File.ReadAllBytes(path));
    }
}
