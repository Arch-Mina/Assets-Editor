using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Windows.Media.Imaging;

namespace Assets_Editor.Editor.SpriteStudio;

// WPF handles PNG compression, filters and pixel formats. APNG adds frame
// controls and sequence numbers around the same compressed PNG image data.
internal static class AnimatedPng
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];
    private static readonly uint[] CrcTable = CreateCrcTable();

    public static bool IsPng(Stream input)
    {
        Span<byte> signature = stackalloc byte[8];
        int count = input.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);
        input.Position = 0;
        return count == signature.Length && signature.SequenceEqual(Signature);
    }

    public static int FrameCount(string path)
    {
        using var input = File.OpenRead(path);
        if (!IsPng(input))
            return 0;
        input.Position = Signature.Length;
        Span<byte> header = stackalloc byte[8];
        while (input.Position < input.Length)
        {
            input.ReadExactly(header);
            int length = ReadInt(header);
            if (length < 0 || length > input.Length - input.Position - 4)
                throw new InvalidDataException("Invalid PNG chunk length.");
            if (header[4..].SequenceEqual("IDAT"u8))
                break;
            if (header[4..].SequenceEqual("acTL"u8) && length == 8)
            {
                input.ReadExactly(header);
                return ReadInt(header);
            }
            input.Position += length + 4L;
        }
        return 0;
    }

    public static void Save(Stream output, IReadOnlyList<BitmapSource> frames, uint delayMs, bool loop)
    {
        if (frames.Count == 0)
            throw new ArgumentException("At least one frame is required.", nameof(frames));

        int width = frames[0].PixelWidth;
        int height = frames[0].PixelHeight;
        byte[] animation = new byte[8];
        WriteInt(animation, frames.Count);
        WriteInt(animation.AsSpan(4), loop ? 0 : 1);
        byte[] control = new byte[26];
        WriteInt(control.AsSpan(4), width);
        WriteInt(control.AsSpan(8), height);
        // Milliseconds are exact for the supported preview intervals.
        BinaryPrimitives.WriteUInt16BigEndian(control.AsSpan(20), checked((ushort)delayMs));
        BinaryPrimitives.WriteUInt16BigEndian(control.AsSpan(22), 1000);

        int sequence = 0;
        output.Write(Signature);
        for (int i = 0; i < frames.Count; i++)
        {
            var frame = frames[i];
            if (frame.PixelWidth != width || frame.PixelHeight != height)
                throw new InvalidDataException("APNG frames must have equal dimensions.");
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(SpritePixels.AsBgra32(frame)));
            using var png = new MemoryStream();
            encoder.Save(png);
            png.Position = Signature.Length;
            foreach (var chunk in ReadChunks(png))
            {
                if (chunk.Type == "IHDR")
                {
                    if (i == 0)
                    {
                        WriteChunk(output, "IHDR"u8, chunk.Data);
                        WriteChunk(output, "acTL"u8, animation);
                    }
                    WriteInt(control, sequence++);
                    WriteChunk(output, "fcTL"u8, control);
                }
                else if (chunk.Type == "IDAT")
                {
                    if (i == 0)
                        WriteChunk(output, "IDAT"u8, chunk.Data);
                    else
                    {
                        var data = new byte[checked(chunk.Data.Length + 4)];
                        WriteInt(data, sequence++);
                        chunk.Data.CopyTo(data, 4);
                        WriteChunk(output, "fdAT"u8, data);
                    }
                }
            }
        }
        WriteChunk(output, "IEND"u8, []);
    }

    public static IEnumerable<BitmapSource> ReadFrames(string path)
    {
        using var input = File.OpenRead(path);
        if (!IsPng(input))
            throw new InvalidDataException("Invalid PNG signature.");
        input.Position = Signature.Length;
        byte[] header = null;
        using var shared = new MemoryStream();
        using var png = new MemoryStream();
        SpritePixels canvas = null;
        int x = 0, y = 0, width = 0, height = 0, sequence = 0;
        byte disposal = 0, blend = 0;
        bool hasData = false;
        foreach (var chunk in ReadChunks(input))
        {
            byte[] data = chunk.Data;
            if ((chunk.Type is "fcTL" or "IEND") && hasData)
            {
                WriteChunk(png, "IEND"u8, []);
                png.Position = 0;
                var frame = BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var previous = disposal == 2 ? canvas.Clone() : null;
                canvas.Draw(SpritePixels.FromBitmapSource(frame), x, y, replace: blend == 0);
                yield return canvas.ToBitmapSource();
                if (disposal == 1)
                {
                    for (int row = y; row < y + height; row++)
                        canvas.Row(row).Slice(x, width).Clear();
                }
                else if (disposal == 2)
                    canvas = previous;
                hasData = false;
            }

            switch (chunk.Type)
            {
                case "IHDR":
                    if (data.Length != 13 || header != null)
                        throw new InvalidDataException("Invalid PNG header.");
                    header = data;
                    canvas = new SpritePixels(ReadInt(data), ReadInt(data.AsSpan(4)));
                    break;
                case "fcTL":
                    if (data.Length != 26 || canvas == null || ReadInt(data) != sequence++)
                        throw new InvalidDataException("Invalid APNG frame control.");
                    width = ReadInt(data.AsSpan(4));
                    height = ReadInt(data.AsSpan(8));
                    x = ReadInt(data.AsSpan(12));
                    y = ReadInt(data.AsSpan(16));
                    disposal = data[24];
                    blend = data[25];
                    if (width <= 0 || height <= 0 || x < 0 || y < 0 ||
                        width > canvas.Width - x || height > canvas.Height - y || disposal > 2 || blend > 1)
                        throw new InvalidDataException("Invalid APNG frame bounds or mode.");
                    WriteInt(header, width);
                    WriteInt(header.AsSpan(4), height);
                    png.SetLength(0);
                    png.Write(Signature);
                    WriteChunk(png, "IHDR"u8, header);
                    shared.Position = 0;
                    shared.CopyTo(png);
                    break;
                case "IDAT":
                    // A default image preceding the first fcTL is a poster, not a frame.
                    if (png.Length > 0)
                    {
                        WriteChunk(png, "IDAT"u8, data);
                        hasData = true;
                    }
                    break;
                case "fdAT":
                    if (png.Length == 0 || data.Length < 4 || ReadInt(data) != sequence++)
                        throw new InvalidDataException("Invalid APNG frame data.");
                    WriteChunk(png, "IDAT"u8, data.AsSpan(4));
                    hasData = true;
                    break;
                case "PLTE":
                case "tRNS":
                    if (png.Length == 0)
                        WriteChunk(shared, System.Text.Encoding.ASCII.GetBytes(chunk.Type), data);
                    break;
            }
        }
    }

    private static IEnumerable<(string Type, byte[] Data)> ReadChunks(Stream input)
    {
        byte[] header = new byte[8];
        byte[] checksum = new byte[4];
        while (true)
        {
            input.ReadExactly(header);
            int length = ReadInt(header);
            if (length < 0 || length > input.Length - input.Position - 4)
                throw new InvalidDataException("Invalid PNG chunk length.");
            var data = new byte[length];
            input.ReadExactly(data);
            input.ReadExactly(checksum);
            if (BinaryPrimitives.ReadUInt32BigEndian(checksum) != Crc(header.AsSpan(4), data))
                throw new InvalidDataException("Invalid PNG checksum.");
            string type = System.Text.Encoding.ASCII.GetString(header, 4, 4);
            yield return (type, data);
            if (type == "IEND")
                yield break;
        }
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> value = stackalloc byte[4];
        WriteInt(value, data.Length);
        output.Write(value);
        output.Write(type);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(value, Crc(type, data));
        output.Write(value);
    }

    private static int ReadInt(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadInt32BigEndian(data);
    private static void WriteInt(Span<byte> data, int value) => BinaryPrimitives.WriteInt32BigEndian(data, value);

    private static uint[] CreateCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint value = i;
            for (int bit = 0; bit < 8; bit++)
                value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xedb88320u;
            table[i] = value;
        }
        return table;
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in type)
            crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        foreach (byte value in data)
            crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        return ~crc;
    }
}
