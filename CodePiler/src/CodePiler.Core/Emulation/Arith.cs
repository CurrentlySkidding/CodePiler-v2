using dnlib.DotNet.Emit;

namespace CodePiler.Core.Emulation;

static class Arith
{
    static ValKind Wide(Val a, Val b)
    {
        if (a.Kind == ValKind.Float || b.Kind == ValKind.Float) return ValKind.Float;
        if (a.Kind == ValKind.Native || b.Kind == ValKind.Native) return ValKind.Native;
        return a.Kind == ValKind.I8 || b.Kind == ValKind.I8 ? ValKind.I8 : ValKind.I4;
    }

    static Val Make(ValKind k, long v) => k == ValKind.I4 ? Val.I4((int)v) : new Val { Kind = k, Bits = v };

    static ulong U(Val v) => v.Kind == ValKind.I4 ? (uint)v.Bits : (ulong)v.Bits;

    public static Val Binary(Code op, Val l, Val r)
    {
        switch (op)
        {
            case Code.Ceq: return Val.I4(Same(l, r) ? 1 : 0);
            case Code.Cgt: return Val.I4(Cmp(l, r, false) > 0 ? 1 : 0);
            case Code.Cgt_Un: return Val.I4(IsRef(l) || IsRef(r) ? Same(l, r) ? 0 : 1 : Cmp(l, r, true) > 0 ? 1 : 0);
            case Code.Clt: return Val.I4(Cmp(l, r, false) < 0 ? 1 : 0);
            case Code.Clt_Un: return Val.I4(Cmp(l, r, true) < 0 ? 1 : 0);
        }
        if (IsRef(l) || IsRef(r)) throw new EmuException("math on a ref, nope");

        if (op is Code.Shl or Code.Shr or Code.Shr_Un)
        {
            int by = r.Int & (l.Kind == ValKind.I4 ? 31 : 63);
            return Make(l.Kind, op switch
            {
                Code.Shl => l.Bits << by,
                Code.Shr => l.Bits >> by,
                _ => (long)(U(l) >> by)
            });
        }

        var k = Wide(l, r);
        if (k == ValKind.Float)
        {
            double x = l.Dbl, y = r.Dbl;
            return Val.R8(op switch
            {
                Code.Add => x + y,
                Code.Sub => x - y,
                Code.Mul => x * y,
                Code.Div => x / y,
                Code.Rem => x % y,
                _ => throw new EmuException("float " + op)
            });
        }

        long a = l.Bits, b = r.Bits;
        if (op is Code.Div or Code.Div_Un or Code.Rem or Code.Rem_Un && b == 0) throw new EmuException("div by zero");
        return Make(k, op switch
        {
            Code.Add or Code.Add_Ovf or Code.Add_Ovf_Un => a + b,
            Code.Sub or Code.Sub_Ovf or Code.Sub_Ovf_Un => a - b,
            Code.Mul or Code.Mul_Ovf or Code.Mul_Ovf_Un => a * b,
            Code.Div => b == -1 ? -a : a / b,
            Code.Rem => b == -1 ? 0 : a % b,
            Code.Div_Un => (long)(U(l) / U(r)),
            Code.Rem_Un => (long)(U(l) % U(r)),
            Code.And => a & b,
            Code.Or => a | b,
            Code.Xor => a ^ b,
            _ => throw new EmuException("bad op " + op)
        });
    }

    public static Val Unary(Code op, Val v)
    {
        if (IsRef(v)) throw new EmuException("bad unary");
        if (v.Kind == ValKind.Float) return Val.R8(-v.Dbl);
        return Make(v.Kind, op == Code.Neg ? -v.Bits : ~v.Bits);
    }

    static bool IsRef(Val v) => v.Kind is ValKind.Obj or ValKind.Ref;

    static bool Same(Val l, Val r)
    {
        if (IsRef(l) && IsRef(r)) return ReferenceEquals(l.Obj, r.Obj);
        if (IsRef(l)) return l.Obj == null && r.Bits == 0;
        if (IsRef(r)) return r.Obj == null && l.Bits == 0;
        if (l.Kind == ValKind.Float) return l.Dbl == r.Dbl;
        return l.Bits == r.Bits;
    }

    static int Cmp(Val l, Val r, bool un)
    {
        if (l.Kind == ValKind.Float) return l.Dbl.CompareTo(r.Dbl);
        return un ? U(l).CompareTo(U(r)) : l.Bits.CompareTo(r.Bits);
    }

    public static bool Branch(Code op, Val l, Val r) => op switch
    {
        Code.Beq or Code.Beq_S => Same(l, r),
        Code.Bne_Un or Code.Bne_Un_S => !Same(l, r),
        Code.Blt or Code.Blt_S => Cmp(l, r, false) < 0,
        Code.Blt_Un or Code.Blt_Un_S => Cmp(l, r, true) < 0,
        Code.Bgt or Code.Bgt_S => Cmp(l, r, false) > 0,
        Code.Bgt_Un or Code.Bgt_Un_S => Cmp(l, r, true) > 0,
        Code.Ble or Code.Ble_S => Cmp(l, r, false) <= 0,
        Code.Ble_Un or Code.Ble_Un_S => Cmp(l, r, true) <= 0,
        Code.Bge or Code.Bge_S => Cmp(l, r, false) >= 0,
        _ => Cmp(l, r, true) >= 0
    };

    public static Val Convert(Code op, Val v)
    {
        if (IsRef(v)) return op is Code.Conv_U or Code.Conv_I ? v : throw new EmuException("bad conv");
        long b = v.Kind == ValKind.Float ? (long)v.Dbl : v.Bits;
        return op switch
        {
            Code.Conv_I1 or Code.Conv_Ovf_I1 or Code.Conv_Ovf_I1_Un => Val.I4((sbyte)b),
            Code.Conv_U1 or Code.Conv_Ovf_U1 or Code.Conv_Ovf_U1_Un => Val.I4((byte)b),
            Code.Conv_I2 or Code.Conv_Ovf_I2 or Code.Conv_Ovf_I2_Un => Val.I4((short)b),
            Code.Conv_U2 or Code.Conv_Ovf_U2 or Code.Conv_Ovf_U2_Un => Val.I4((ushort)b),
            Code.Conv_I4 or Code.Conv_U4 or Code.Conv_Ovf_I4 or Code.Conv_Ovf_U4 or Code.Conv_Ovf_I4_Un or Code.Conv_Ovf_U4_Un => Val.I4((int)b),
            Code.Conv_I8 or Code.Conv_Ovf_I8 => Val.I8(b),
            Code.Conv_U8 or Code.Conv_Ovf_U8 or Code.Conv_Ovf_U8_Un or Code.Conv_Ovf_I8_Un => Val.I8(v.Kind == ValKind.I4 ? (uint)b : b),
            Code.Conv_I or Code.Conv_Ovf_I => Val.Native(b),
            Code.Conv_U or Code.Conv_Ovf_U or Code.Conv_Ovf_U_Un or Code.Conv_Ovf_I_Un => Val.Native(v.Kind == ValKind.I4 ? (uint)b : b),
            Code.Conv_R4 => Val.R8(v.Kind == ValKind.Float ? (float)v.Dbl : (float)b),
            Code.Conv_R8 => Val.R8(v.Kind == ValKind.Float ? v.Dbl : b),
            Code.Conv_R_Un => Val.R8(U(v)),
            _ => throw new EmuException("conv? " + op)
        };
    }
}
