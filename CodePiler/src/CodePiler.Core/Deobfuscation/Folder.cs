using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

// squashes 5*3^7 style noise into actual numbers
static class Folder
{
    public static bool IsUnary(Code c) => c is Code.Neg or Code.Not or Code.Conv_I4 or Code.Conv_U4 or Code.Conv_I1 or Code.Conv_U1 or Code.Conv_I2 or Code.Conv_U2;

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

        // locals nobody reads
        var read = new HashSet<Local>();
        foreach (var i in il)
            if (i.Operand is Local l && i.OpCode.Code != Code.Stloc) read.Add(l);
        foreach (var i in il)
            if (i is { OpCode.Code: Code.Stloc, Operand: Local l } && !read.Contains(l) && l.Type.ElementType is ElementType.I4 or ElementType.U4 && i.OpCode.Code == Code.Stloc)
            {
                i.OpCode = OpCodes.Pop;
                i.Operand = null;
                any = true;
            }

        bool again = true;
        while (again)
        {
            again = false;
            var targets = Targets(m);
            for (int i = 0; i < il.Count; i++)
            {
                var c = il[i].OpCode.Code;
                int a = Prev(i, targets);
                if (a < 0) continue;

                if (c == Code.Pop && il[a].OpCode.Code is Code.Ldc_I4 or Code.Ldloc or Code.Dup or Code.Ldstr or Code.Ldnull or Code.Ldarg && c == Code.Pop)
                {
                    Kill(a, i);
                    continue;
                }
                if (c == Code.Pop && IsMath(il[a].OpCode.Code) && il[a].OpCode.Code is not (Code.Div or Code.Rem or Code.Div_Un or Code.Rem_Un))
                {
                    bool two = !IsUnary(il[a].OpCode.Code);
                    il[a].OpCode = two ? OpCodes.Pop : OpCodes.Nop;
                    any = again = true;
                    continue;
                }
                if (!IsMath(c) || il[a].OpCode.Code != Code.Ldc_I4) continue;

                if (IsUnary(c))
                {
                    // conv.i4 on a literal, whatever
                    if (Try(c, Val.I4((int)il[a].Operand)) is { Kind: ValKind.I4 } u)
                    {
                        il[a].Operand = u.Int;
                        Kill(i);
                    }
                    continue;
                }
                int b = Prev(a, targets);
                if (b < 0 || il[b].OpCode.Code != Code.Ldc_I4) continue;
                if (Try(c, Val.I4((int)il[b].Operand), Val.I4((int)il[a].Operand)) is { Kind: ValKind.I4 } r)
                {
                    il[b].Operand = r.Int;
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
