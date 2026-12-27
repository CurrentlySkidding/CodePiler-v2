using dnlib.DotNet;

namespace CodePiler.Core.Emulation;

enum ValKind : byte { Obj, I4, I8, Native, Float, Ref }

struct Val
{
    public ValKind Kind;
    public long Bits;
    public object Obj;

    public static Val Null => default;
    public static Val I4(int v) => new() { Kind = ValKind.I4, Bits = v };
    public static Val I8(long v) => new() { Kind = ValKind.I8, Bits = v };
    public static Val Native(long v) => new() { Kind = ValKind.Native, Bits = v };
    public static Val R8(double v) => new() { Kind = ValKind.Float, Bits = BitConverter.DoubleToInt64Bits(v) };
    public static Val Of(object o) => new() { Kind = ValKind.Obj, Obj = o };
    public static Val Ref(Slot s) => new() { Kind = ValKind.Ref, Obj = s };

    public readonly int Int => (int)Bits;
    public readonly double Dbl => BitConverter.Int64BitsToDouble(Bits);

    public readonly bool IsTrue => Kind switch
    {
        ValKind.Obj or ValKind.Ref => Obj != null,
        ValKind.Float => Dbl != 0,
        _ => Bits != 0
    };
}

class EmuException(string msg) : Exception(msg);

// anything you can point at
abstract class Slot
{
    public abstract Val Get();
    public abstract void Set(Val v);
}

class ValSlot(Val[] store, int idx) : Slot
{
    public Val[] Store => store;
    public int Index => idx;
    public override Val Get() => store[idx];
    public override void Set(Val v) => store[idx] = v;
}

class ArraySlot(Array arr, int idx) : Slot
{
    public Array Arr => arr;
    public int Index => idx;
    public override Val Get() => Conv.FromClr(arr.GetValue(idx));
    public override void Set(Val v) => Conv.Store(arr, idx, v);
}

class EmuObject
{
    public TypeDef Type;
    public Val[] Fields;
    public Dictionary<FieldDef, int> Map;

    public EmuObject Copy()
    {
        var o = new EmuObject { Type = Type, Map = Map, Fields = (Val[])Fields.Clone() };
        for (int i = 0; i < o.Fields.Length; i++)
            if (o.Fields[i].Kind == ValKind.Obj && o.Fields[i].Obj is EmuObject { Type.IsValueType: true } inner)
                o.Fields[i].Obj = inner.Copy();
        return o;
    }
}

class EmuArray
{
    public TypeSig Elem;
    public Val[] Items;
}

class EmuDelegate
{
    public Val Target;
    public IMethod Method;
}

class MethodPtr { public IMethod Method; }

class TypeToken { public TypeSig Sig; }

class FieldToken { public FieldDef Field; }

class MethodToken { public IMethod Method; }

class FakeDynamicMethod
{
    public string Name;
    public TypeSig RetType;
    public TypeSig[] ParamTypes = [];
    public byte[] Code;
    public byte[] LocalSig;
    public byte[] Exceptions;
    public Dictionary<int, object> Tokens = new();
    public List<(dnlib.DotNet.Emit.OpCode Op, object Arg)> Emitted = new();
    public List<TypeSig> Locals = new();
    public List<FakeLabel> Labels = new();
    int nextTok = 1;

    public int AddToken(int table, object target)
    {
        int tok = (table << 24) | nextTok++;
        Tokens[tok] = target;
        return tok;
    }
}

class FakeDynamicILInfo(FakeDynamicMethod dm)
{
    public FakeDynamicMethod Dm => dm;
}

class FakeILGenerator(FakeDynamicMethod dm)
{
    public FakeDynamicMethod Dm => dm;
}

class FakeLocal(int index, TypeSig type)
{
    public int Index => index;
    public TypeSig Type => type;
}

class FakeLabel(int id)
{
    public int Id => id;
    public int Offset = -1;
}

class FakeDynamicDelegate(FakeDynamicMethod dm)
{
    public FakeDynamicMethod Dm => dm;
}

class FakeSignatureHelper
{
    public List<TypeSig> Args = new();
    public byte[] BuildLocalSig(ModuleDef mod)
    {
        var sig = new LocalSig();
        foreach (var a in Args) sig.Locals.Add(a ?? mod.CorLibTypes.Object);
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((byte)0x07); // LOCAL_SIG
        WriteCompressedUInt(bw, (uint)sig.Locals.Count);
        foreach (var l in sig.Locals) WriteType(bw, l);
        return ms.ToArray();
    }
    static void WriteCompressedUInt(BinaryWriter bw, uint v)
    {
        if (v <= 0x7F) bw.Write((byte)v);
        else if (v <= 0x3FFF) { bw.Write((byte)((v >> 8) | 0x80)); bw.Write((byte)v); }
        else { bw.Write((byte)((v >> 24) | 0xC0)); bw.Write((byte)(v >> 16)); bw.Write((byte)(v >> 8)); bw.Write((byte)v); }
    }
    static void WriteType(BinaryWriter bw, TypeSig t)
    {
        switch (t.ElementType)
        {
            case ElementType.Boolean: bw.Write((byte)0x02); break;
            case ElementType.Char: bw.Write((byte)0x03); break;
            case ElementType.I1: bw.Write((byte)0x04); break;
            case ElementType.U1: bw.Write((byte)0x05); break;
            case ElementType.I2: bw.Write((byte)0x06); break;
            case ElementType.U2: bw.Write((byte)0x07); break;
            case ElementType.I4: bw.Write((byte)0x08); break;
            case ElementType.U4: bw.Write((byte)0x09); break;
            case ElementType.I8: bw.Write((byte)0x0A); break;
            case ElementType.U8: bw.Write((byte)0x0B); break;
            case ElementType.R4: bw.Write((byte)0x0C); break;
            case ElementType.R8: bw.Write((byte)0x0D); break;
            case ElementType.String: bw.Write((byte)0x0E); break;
            default: bw.Write((byte)0x1C); break; // object fallback; DecodeRawIl uses LocalSig or ResolveVar
        }
    }
}

// stand-ins for runtime stuff we never actually hand over
class FakeAssembly { public byte[] Raw; }

class FakeModule;

class FakeDomain;

class FakeHandle { public object Target; public long Addr; }

static class Conv
{
    public static Val FromClr(object o) => o switch
    {
        null => Val.Null,
        bool b => Val.I4(b ? 1 : 0),
        char c => Val.I4(c),
        byte b => Val.I4(b),
        sbyte b => Val.I4(b),
        short s => Val.I4(s),
        ushort s => Val.I4(s),
        int i => Val.I4(i),
        uint i => Val.I4((int)i),
        long l => Val.I8(l),
        ulong l => Val.I8((long)l),
        float f => Val.R8(f),
        double d => Val.R8(d),
        IntPtr p => Val.Native(p),
        UIntPtr p => Val.Native((long)(ulong)p),
        _ when o.GetType().IsEnum => FromClr(Convert.ChangeType(o, Enum.GetUnderlyingType(o.GetType()))),
        _ => Val.Of(o)
    };

    public static object ToClr(Val v, Type t)
    {
        if (t.IsByRef) t = t.GetElementType();
        if (v.Kind == ValKind.Obj)
        {
            if (v.Obj == null) return null;
            if (t.IsInstanceOfType(v.Obj)) return v.Obj;
            throw new EmuException($"cant pass {v.Obj.GetType().Name} as {t.Name}");
        }
        if (v.Kind == ValKind.Ref) return ToClr(((Slot)v.Obj).Get(), t);
        if (t.IsEnum) return Enum.ToObject(t, v.Bits);

        double Num() => v.Kind == ValKind.Float ? v.Dbl : v.Bits;
        return Type.GetTypeCode(t) switch
        {
            TypeCode.Boolean => v.Bits != 0,
            TypeCode.Char => (char)v.Bits,
            TypeCode.Byte => (byte)v.Bits,
            TypeCode.SByte => (sbyte)v.Bits,
            TypeCode.Int16 => (short)v.Bits,
            TypeCode.UInt16 => (ushort)v.Bits,
            TypeCode.Int32 => (int)v.Bits,
            TypeCode.UInt32 => (uint)v.Bits,
            TypeCode.Int64 => v.Bits,
            TypeCode.UInt64 => (ulong)v.Bits,
            TypeCode.Single => (float)Num(),
            TypeCode.Double => Num(),
            _ when t == typeof(IntPtr) => (IntPtr)v.Bits,
            _ when t == typeof(UIntPtr) => (UIntPtr)(ulong)v.Bits,
            _ when t == typeof(object) => v.Kind == ValKind.I8 ? v.Bits : v.Kind == ValKind.Float ? v.Dbl : v.Int,
            _ => throw new EmuException("cant convert to " + t.Name)
        };
    }

    public static void Store(Array arr, int idx, Val v)
    {
        // hot path, lzma hammers this
        switch (arr)
        {
            case byte[] a: a[idx] = (byte)v.Bits; break;
            case int[] a: a[idx] = (int)v.Bits; break;
            case uint[] a: a[idx] = (uint)v.Bits; break;
            case char[] a: a[idx] = (char)v.Bits; break;
            case object[] a when v.Kind == ValKind.Obj: a[idx] = v.Obj; break;
            default: arr.SetValue(ToClr(v, arr.GetType().GetElementType()), idx); break;
        }
    }

    public static Val Load(Array arr, int idx) => arr switch
    {
        byte[] a => Val.I4(a[idx]),
        int[] a => Val.I4(a[idx]),
        uint[] a => Val.I4((int)a[idx]),
        char[] a => Val.I4(a[idx]),
        object[] a => Val.Of(a[idx]),
        _ => FromClr(arr.GetValue(idx))
    };
}
