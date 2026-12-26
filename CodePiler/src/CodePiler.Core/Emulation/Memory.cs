using System.Buffers.Binary;

namespace CodePiler.Core.Emulation;

// fake address space so pointer code has something to chew on
class Memory
{
    readonly List<(long Base, byte[] Data)> regions = new();
    long next = 0x10000000;

    public long Map(byte[] data)
    {
        long at = next;
        regions.Add((at, data));
        next += (data.Length + 0x1FFFF) & ~0xFFFFL;
        return at;
    }

    Span<byte> At(long addr, int size)
    {
        foreach (var (b, data) in regions)
            if (addr >= b && addr + size <= b + data.Length)
                return data.AsSpan((int)(addr - b), size);
        throw new EmuException($"bad pointer 0x{addr:X}");
    }

    public long Read(long addr, int size, bool signed)
    {
        var s = At(addr, size);
        return size switch
        {
            1 => signed ? (sbyte)s[0] : s[0],
            2 => signed ? BinaryPrimitives.ReadInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16LittleEndian(s),
            4 => BinaryPrimitives.ReadInt32LittleEndian(s),
            _ => BinaryPrimitives.ReadInt64LittleEndian(s)
        };
    }

    public void Write(long addr, int size, long v)
    {
        var s = At(addr, size);
        switch (size)
        {
            case 1: s[0] = (byte)v; break;
            case 2: BinaryPrimitives.WriteInt16LittleEndian(s, (short)v); break;
            case 4: BinaryPrimitives.WriteInt32LittleEndian(s, (int)v); break;
            default: BinaryPrimitives.WriteInt64LittleEndian(s, v); break;
        }
    }

    public void Copy(long from, byte[] dst, int at, int len) => At(from, len).CopyTo(dst.AsSpan(at, len));
    public void Copy(byte[] src, int at, long to, int len) => src.AsSpan(at, len).CopyTo(At(to, len));
}
