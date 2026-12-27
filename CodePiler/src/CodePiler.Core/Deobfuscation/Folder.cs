using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

// squashes 5*3^7, 64-bit opaque math, and constant-length expressions into actual numbers
static class Folder
{
    public static bool IsUnary(Code c) => c is Code.Neg or Code.Not or Code.Conv_I4 or Code.Conv_U4 or Code.Conv_I1 or Code.Conv_U1 or Code.Conv_I2 or Code.Conv_U2 or Code.Conv_I8 or Code.Conv_U8 or Code.Conv_R8;

    public static bool IsMath(Code c) => IsUnary(c) || c is Code.Add or Code.Sub or Code.Mul or Code.Div or Code.Div_Un or Code.Rem or Code.Rem_Un
        or Code.And or Code.Or or Code.Xor or Code.Shl or Code.Shr or Code.Shr_Un or Code.Ceq or Code.Cgt or Code.Cgt_Un or Code.Clt or Code.Clt_Un;

    public static Val? Try(Code c, Val? v)
    {
        if (v is not { } x) return null;
        return c is Code.Neg or Code.Not ? Arith.Unary(c, x) : Arith.Convert(c, x);
    }

    public static Val? Try(Code c, Val? l, Val? r)
    {
        if (l is not { } a || r is not { } b) return null;
        if (c is Code.Div or Code.Div_Un or Code.Rem or Code.Rem_Un && b.Bits == 0) return null;
        return Arith.Binary(c, a, b);
    }

    public static bool Fold(MethodDef m)
    {
        var il = m.Body.Instructions;
        bool any = false;

        bool again = true;
        while (again)
        {
            again = false;
            var targets = Targets(m);
            if (PropagateConstLocals(m, il, targets))
            {
                any = again = true;
                targets = Targets(m);
            }

            // locals nobody reads (unless address-taken via ldloca)
            var read = new HashSet<Local>();
            foreach (var x in il)
                if (x.Operand is Local l && x.OpCode.Code != Code.Stloc) read.Add(l);
            foreach (var x in il)
                if (x is { OpCode.Code: Code.Stloc, Operand: Local l } && !read.Contains(l) &&
                    l.Type.ElementType is ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8 or ElementType.R4 or ElementType.R8)
                {
                    x.OpCode = OpCodes.Pop;
                    x.Operand = null;
                    any = again = true;
                }

            for (int i = 0; i < il.Count; i++)
            {
                var c = il[i].OpCode.Code;

                // sizeof(Guid) / sizeof(Decimal) -> 16
                if (c == Code.Sizeof && il[i].Operand is ITypeDefOrRef tr && tr.FullName is "System.Guid" or "System.Decimal")
                {
                    il[i].OpCode = OpCodes.Ldc_I4;
                    il[i].Operand = 16;
                    any = again = true;
                    continue;
                }

                int a = Prev(i, targets);
                if (a < 0) continue;

                // string.Empty.Length -> 0
                if (c is Code.Call or Code.Callvirt && il[i].Operand is IMethod gm &&
                    gm.Name == "get_Length" && gm.DeclaringType?.FullName == "System.String" &&
                    il[a].OpCode.Code == Code.Ldsfld && il[a].Operand is IField ef &&
                    ef.Name == "Empty" && ef.DeclaringType?.FullName == "System.String")
                {
                    il[a].OpCode = OpCodes.Ldc_I4;
                    il[a].Operand = 0;
                    Kill(i);
                    continue;
                }

                // Array.Empty<T>().Length -> 0
                if (c == Code.Ldlen && il[a].OpCode.Code == Code.Call && il[a].Operand is IMethod ae &&
                    ae.Name == "Empty" && ae.DeclaringType?.FullName == "System.Array")
                {
                    il[a].OpCode = OpCodes.Ldc_I4;
                    il[a].Operand = 0;
                    Kill(i);
                    continue;
                }

                // BitConverter.Int64BitsToDouble(const) -> ldc.r8
                if (c == Code.Call && il[i].Operand is IMethod bc1 && bc1.DeclaringType?.FullName == "System.BitConverter" &&
                    bc1.Name == "Int64BitsToDouble" && il[a].OpCode.Code == Code.Ldc_I8 && il[a].Operand is long lBits)
                {
                    il[a].OpCode = OpCodes.Ldc_R8;
                    il[a].Operand = BitConverter.Int64BitsToDouble(lBits);
                    Kill(i);
                    continue;
                }

                // BitConverter.DoubleToInt64Bits(const) -> ldc.i8
                if (c == Code.Call && il[i].Operand is IMethod bc2 && bc2.DeclaringType?.FullName == "System.BitConverter" &&
                    bc2.Name == "DoubleToInt64Bits" && il[a].OpCode.Code == Code.Ldc_R8 && il[a].Operand is double dBits)
                {
                    il[a].OpCode = OpCodes.Ldc_I8;
                    il[a].Operand = BitConverter.DoubleToInt64Bits(dBits);
                    Kill(i);
                    continue;
                }

                // double.IsNaN(const) -> ldc.i4
                if (c == Code.Call && il[i].Operand is IMethod dn && dn.DeclaringType?.FullName == "System.Double" &&
                    dn.Name == "IsNaN" && il[a].OpCode.Code == Code.Ldc_R8 && il[a].Operand is double dNan)
                {
                    il[a].OpCode = OpCodes.Ldc_I4;
                    il[a].Operand = double.IsNaN(dNan) ? 1 : 0;
                    Kill(i);
                    continue;
                }

                if (c == Code.Pop && il[a].OpCode.Code is Code.Ldc_I4 or Code.Ldc_I8 or Code.Ldc_R4 or Code.Ldc_R8 or Code.Ldloc or Code.Ldloca or Code.Dup or Code.Ldstr or Code.Ldnull or Code.Ldarg)
                {
                    Kill(a, i);
                    continue;
                }
                if (c == Code.Pop && (il[a].OpCode.Code is Code.Ldind_I8 or Code.Ldind_R8 ||
                    (IsMath(il[a].OpCode.Code) && il[a].OpCode.Code is not (Code.Div or Code.Rem or Code.Div_Un or Code.Rem_Un))))
                {
                    bool two = !IsUnary(il[a].OpCode.Code) && il[a].OpCode.Code is not (Code.Ldind_I8 or Code.Ldind_R8);
                    il[a].OpCode = two ? OpCodes.Pop : OpCodes.Nop;
                    any = again = true;
                    continue;
                }

                // Zero identities: (expr ^ 0) -> expr, (expr + 0) -> expr, (expr & 0) -> pop; ldc.i4 0
                if (c is Code.Xor or Code.Add or Code.Sub && il[a].OpCode.Code == Code.Ldc_I4 && (int)il[a].Operand == 0)
                {
                    Kill(a, i);
                    continue;
                }
                if (c is Code.Xor or Code.Add or Code.Sub && il[a].OpCode.Code == Code.Ldc_I8 && (long)il[a].Operand == 0L)
                {
                    Kill(a, i);
                    continue;
                }
                if (c is Code.And or Code.Mul && il[a].OpCode.Code == Code.Ldc_I4 && (int)il[a].Operand == 0)
                {
                    il[a].OpCode = OpCodes.Pop;
                    il[a].Operand = null;
                    il[i].OpCode = OpCodes.Ldc_I4;
                    il[i].Operand = 0;
                    any = again = true;
                    continue;
                }
                if (c is Code.And or Code.Mul && il[a].OpCode.Code == Code.Ldc_I8 && (long)il[a].Operand == 0L)
                {
                    il[a].OpCode = OpCodes.Pop;
                    il[a].Operand = null;
                    il[i].OpCode = OpCodes.Ldc_I8;
                    il[i].Operand = 0L;
                    any = again = true;
                    continue;
                }

                if (!IsMath(c)) continue;

                if (IsUnary(c))
                {
                    if (TryReadConst(il[a], out var uVal) && Try(c, uVal) is { } uRes)
                    {
                        WriteConst(il[a], uRes);
                        Kill(i);
                    }
                    continue;
                }

                int b = Prev(a, targets);
                if (b < 0 || !TryReadConst(il[b], out var lVal) || !TryReadConst(il[a], out var rVal)) continue;
                if (Try(c, lVal, rVal) is { } res)
                {
                    WriteConst(il[b], res);
                    Kill(a, i);
                }
            }
        }
        return any;

        int Prev(int i, HashSet<Instruction> t)
        {
            if (t.Contains(il[i])) return -1;
            for (int k = i - 1; k >= 0; k--)
            {
                if (il[k].OpCode.Code != Code.Nop) return k;
                if (t.Contains(il[k])) return -1;
            }
            return -1;
        }

        void Kill(params int[] which)
        {
            foreach (int k in which)
            {
                il[k].OpCode = OpCodes.Nop;
                il[k].Operand = null;
            }
            any = again = true;
        }
    }

    static bool PropagateConstLocals(MethodDef m, IList<Instruction> il, HashSet<Instruction> targets)
    {
        var stores = new Dictionary<Local, int>();
        var unsafeLoc = new HashSet<Local>();
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].Operand is not Local l) continue;
            var c = il[i].OpCode.Code;
            if (c == Code.Stloc)
            {
                if (stores.ContainsKey(l)) unsafeLoc.Add(l);
                else stores[l] = i;
            }
            else if (c == Code.Ldloca)
            {
                int n = i + 1;
                while (n < il.Count && il[n].OpCode.Code == Code.Nop) n++;
                if (n >= il.Count || il[n].OpCode.Code is not (Code.Ldind_I8 or Code.Ldind_R8) || targets.Contains(il[n]))
                    unsafeLoc.Add(l);
            }
            else if (c != Code.Ldloc) unsafeLoc.Add(l);
        }
        if (m.Body.ExceptionHandlers.Count > 0) return false;

        bool changed = false;
        foreach (var (l, si) in stores)
        {
            if (unsafeLoc.Contains(l) || targets.Contains(il[si])) continue;
            int a = si - 1;
            while (a >= 0 && il[a].OpCode.Code == Code.Nop) a--;
            if (a < 0 || !TryReadConst(il[a], out var val)) continue;

            // ensure single store precedes all reads and no backward branch jumps over/before it
            bool ok = true;
            for (int i = 0; i < il.Count && ok; i++)
            {
                if (il[i].Operand is Local rl && rl == l && i < si) ok = false;
                if (il[i].Operand is Instruction bt && il.IndexOf(bt) <= si && i > si) ok = false;
            }
            if (!ok) continue;

            for (int i = si + 1; i < il.Count; i++)
            {
                if (il[i].Operand is not Local rl || rl != l) continue;
                if (il[i].OpCode.Code == Code.Ldloc)
                {
                    WriteConst(il[i], val);
                    changed = true;
                }
                else if (il[i].OpCode.Code == Code.Ldloca)
                {
                    int n = i + 1;
                    while (n < il.Count && il[n].OpCode.Code == Code.Nop) n++;
                    if (n < il.Count && il[n].OpCode.Code == Code.Ldind_R8 && val.Kind == ValKind.I8)
                    {
                        il[i].OpCode = OpCodes.Nop;
                        il[i].Operand = null;
                        il[n].OpCode = OpCodes.Ldc_R8;
                        il[n].Operand = BitConverter.Int64BitsToDouble(val.Bits);
                        changed = true;
                    }
                    else if (n < il.Count && il[n].OpCode.Code == Code.Ldind_I8 && val.Kind == ValKind.Float)
                    {
                        il[i].OpCode = OpCodes.Nop;
                        il[i].Operand = null;
                        il[n].OpCode = OpCodes.Ldc_I8;
                        il[n].Operand = BitConverter.DoubleToInt64Bits(val.Dbl);
                        changed = true;
                    }
                }
            }
        }
        return changed;
    }

    static bool TryReadConst(Instruction ins, out Val val)
    {
        switch (ins.OpCode.Code)
        {
            case Code.Ldc_I4:
                val = Val.I4((int)ins.Operand);
                return true;
            case Code.Ldc_I8:
                val = Val.I8((long)ins.Operand);
                return true;
            case Code.Ldc_R8:
                val = Val.R8((double)ins.Operand);
                return true;
            default:
                val = default;
                return false;
        }
    }

    static void WriteConst(Instruction ins, Val val)
    {
        switch (val.Kind)
        {
            case ValKind.I4:
                ins.OpCode = OpCodes.Ldc_I4;
                ins.Operand = val.Int;
                break;
            case ValKind.I8:
                ins.OpCode = OpCodes.Ldc_I8;
                ins.Operand = val.Bits;
                break;
            case ValKind.Float:
                ins.OpCode = OpCodes.Ldc_R8;
                ins.Operand = val.Dbl;
                break;
        }
    }

    public static HashSet<Instruction> Targets(MethodDef m)
    {
        var t = new HashSet<Instruction>();
        foreach (var i in m.Body.Instructions)
        {
            if (i.Operand is Instruction x) t.Add(x);
            if (i.Operand is IList<Instruction> xs) t.UnionWith(xs);
        }
        foreach (var eh in m.Body.ExceptionHandlers)
            foreach (var x in new[] { eh.TryStart, eh.TryEnd, eh.HandlerStart, eh.HandlerEnd, eh.FilterStart })
                if (x != null) t.Add(x);
        return t;
    }
}
