using System;
using System.IO;
using System.Text;

namespace AIPanel;

public sealed class GgufSummary
{
    public string Name { get; set; } = "";
    public string Architecture { get; set; } = "";
    public long ContextLength { get; set; }
    public long BlockCount { get; set; }
}

public static class GgufReader
{
    public static GgufSummary? TryRead(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);
            var magicBytes = br.ReadBytes(4);
            if (magicBytes.Length != 4 || Encoding.ASCII.GetString(magicBytes) != "GGUF")
                return null;

            _ = br.ReadUInt32();          // version
            _ = br.ReadUInt64();          // tensor count
            ulong kvCount = br.ReadUInt64();
            var info = new GgufSummary();

            for (ulong i = 0; i < kvCount; i++)
            {
                string key = ReadString(br);
                uint type = br.ReadUInt32();

                if (key == "general.name" && type == 8)
                {
                    info.Name = ReadString(br);
                }
                else if (key == "general.architecture" && type == 8)
                {
                    info.Architecture = ReadString(br);
                }
                else if (key.EndsWith(".context_length", StringComparison.Ordinal) && IsInteger(type))
                {
                    info.ContextLength = ReadInteger(br, type);
                }
                else if (key.EndsWith(".block_count", StringComparison.Ordinal) && IsInteger(type))
                {
                    info.BlockCount = ReadInteger(br, type);
                }
                else
                {
                    SkipValue(br, type);
                }
            }

            return info;
        }
        catch
        {
            return null;
        }
    }

    private static bool IsInteger(uint t) => t is 0 or 1 or 2 or 3 or 4 or 5 or 10 or 11;

    private static long ReadInteger(BinaryReader br, uint type) => type switch
    {
        0 => br.ReadByte(),
        1 => br.ReadSByte(),
        2 => br.ReadUInt16(),
        3 => br.ReadInt16(),
        4 => br.ReadUInt32(),
        5 => br.ReadInt32(),
        10 => checked((long)br.ReadUInt64()),
        11 => br.ReadInt64(),
        _ => 0
    };

    private static string ReadString(BinaryReader br)
    {
        ulong len = br.ReadUInt64();
        if (len > 4 * 1024 * 1024 || len > (ulong)(br.BaseStream.Length - br.BaseStream.Position))
            throw new InvalidDataException("GGUF string too large");
        var bytes = br.ReadBytes((int)len);
        if (bytes.Length != (int)len)
            throw new EndOfStreamException();
        return Encoding.UTF8.GetString(bytes);
    }

    private static int FixedSize(uint type) => type switch
    {
        0 or 1 or 7 => 1,
        2 or 3 => 2,
        4 or 5 or 6 => 4,
        10 or 11 or 12 => 8,
        _ => -1
    };

    private static void SkipValue(BinaryReader br, uint type)
    {
        int size = FixedSize(type);
        if (size > 0)
        {
            br.BaseStream.Seek(size, SeekOrigin.Current);
            return;
        }
        if (type == 8)
        {
            ulong len = br.ReadUInt64();
            if (len > (ulong)br.BaseStream.Length - (ulong)br.BaseStream.Position)
                throw new EndOfStreamException();
            br.BaseStream.Seek((long)len, SeekOrigin.Current);
            return;
        }
        if (type == 9)
        {
            uint elemType = br.ReadUInt32();
            ulong count = br.ReadUInt64();
            int elemSize = FixedSize(elemType);
            if (elemSize > 0)
            {
                br.BaseStream.Seek(checked((long)count * elemSize), SeekOrigin.Current);
                return;
            }
            for (ulong i = 0; i < count; i++)
                SkipValue(br, elemType);
            return;
        }
        throw new InvalidDataException("unknown GGUF metadata type");
    }
}
