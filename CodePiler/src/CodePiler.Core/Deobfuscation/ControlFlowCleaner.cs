using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

// flattened methods are one big while(switch) with a state var. we track that var as a constant
// and wire every block straight to where it was gonna jump anyway
class ControlFlowCleaner
{
    class Block
    {
        public int Start, End; // end is exclusive
        public int Region;
        public bool Pure;
        public Val?[] In;
    }

    record Hop(Block To, Val?[] Locals, int Popped, List<Val> Pushed, List<(int Local, Val V)> Stores);

    readonly MethodDef method;
    readonly CilBody body;
    readonly bool foldBranches;
    List<Block> blocks;
    Dictionary<Instruction, Block> blockAt;
    Dictionary<Block, List<Hop>> hops;
    bool[] tracked;
    HashSet<int> stateLocals;
    HashSet<int> handlerWrites;

    ControlFlowCleaner(MethodDef m, bool foldBranches)
    {
        method = m;
        body = m.Body;
        this.foldBranches = foldBranches;
    }

    public static bool Clean(MethodDef m, bool foldBranches)
    {
        if (m.Body == null || m.Body.Instructions.Count < 3 || m.Body.Instructions.Count > 60000) return false;
        m.Body.SimplifyBranches();
        m.Body.SimplifyMacros(m.Parameters);

        bool any = false;
        for (int round = 0; round < 6; round++)
        {
            bool did = new ControlFlowCleaner(m, foldBranches).Pass();
            if (did || foldBranches || any) did |= Folder.Fold(m);
            if (did || foldBranches || any) did |= RemoveDead(m);
            if (!did) break;
            any = true;
        }
        if (any)
        {
            new ControlFlowCleaner(m, foldBranches).Straighten();
            while (Folder.Fold(m) | RemoveDead(m)) { }
        }
        m.Body.OptimizeMacros();
        m.Body.OptimizeBranches();
        return any;
    }

    public static bool LooksFlattened(MethodDef m)
    {
        var il = m.Body?.Instructions;
        if (il == null) return false;
        for (int i = 2; i < il.Count; i++)
        {
            if (il[i].OpCode.Code != Code.Switch) continue;
            var p = il[i - 1].OpCode.Code;
            if ((p == Code.Rem_Un && il[i - 2].IsLdcI4()) || p is Code.Xor or Code.And or Code.Add or Code.Sub or Code.Ldloc or Code.Ldloc_S)
                return true;
        }
        return false;
    }

    bool Pass()
    {
        Split();
        if (!blocks.Any(b => b.Pure && Last(b).OpCode.Code == Code.Switch) && !foldBranches) return false;

        FindTracked();
        hops = new();
        var work = new Queue<Block>();
        Merge(blocks[0], new Val?[tracked.Length], work);
        foreach (var eh in body.ExceptionHandlers)
        {
            Merge(blockAt[eh.HandlerStart], new Val?[tracked.Length], work);
            if (eh.FilterStart != null) Merge(blockAt[eh.FilterStart], new Val?[tracked.Length], work);
        }

        int guard = blocks.Count * 200 + 1000;
        while (work.Count > 0)
        {
            if (guard-- <= 0) return false;
            var b = work.Dequeue();
            hops[b] = Walk(b);
            foreach (var h in hops[b].Where(h => h.To != null)) Merge(h.To, h.Locals, work);
        }
        foreach (var b in blocks)
            if (b.In != null) hops[b] = Walk(b);
        return Rewrite();
    }

    static void Merge(Block b, Val?[] s, Queue<Block> work)
    {
        if (b.In == null)
        {
            b.In = (Val?[])s.Clone();
            work.Enqueue(b);
            return;
        }
        bool changed = false;
        for (int i = 0; i < s.Length; i++)
            if (b.In[i] is { } v && !(s[i] is { } o && o.Bits == v.Bits && o.Kind == v.Kind))
            {
                b.In[i] = null;
                changed = true;
            }
        if (changed) work.Enqueue(b);
    }

    Instruction Last(Block b) => body.Instructions[b.End - 1];

    void Split()
    {
        var il = body.Instructions;
        var heads = new HashSet<Instruction> { il[0] };
        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].Operand is Instruction t) heads.Add(t);
            if (il[i].Operand is IList<Instruction> ts) heads.UnionWith(ts);
            if (il[i].OpCode.FlowControl is FlowControl.Branch or FlowControl.Cond_Branch or FlowControl.Return or FlowControl.Throw && i + 1 < il.Count) heads.Add(il[i + 1]);
        }
        foreach (var eh in body.ExceptionHandlers)
            foreach (var x in new[] { eh.TryStart, eh.TryEnd, eh.HandlerStart, eh.HandlerEnd, eh.FilterStart })
                if (x != null) heads.Add(x);

        blocks = new();
        blockAt = new();
        for (int i = 0; i < il.Count; i++)
        {
            if (heads.Contains(il[i]))
            {
                if (blocks.Count > 0) blocks[^1].End = i;
                blocks.Add(new Block { Start = i });
                blockAt[il[i]] = blocks[^1];
            }
        }
        blocks[^1].End = il.Count;

        var pos = new Dictionary<Instruction, int>();
        for (int i = 0; i < il.Count; i++) pos[il[i]] = i;
        int At(Instruction x) => x == null ? il.Count : pos[x];
        foreach (var b in blocks)
        {
            var h = new HashCode();
            for (int e = 0; e < body.ExceptionHandlers.Count; e++)
            {
                var eh = body.ExceptionHandlers[e];
                if (b.Start >= At(eh.TryStart) && b.Start < At(eh.TryEnd)) h.Add(e * 3 + 1);
                if (b.Start >= At(eh.HandlerStart) && b.Start < At(eh.HandlerEnd)) h.Add(e * 3 + 2);
                if (eh.FilterStart != null && b.Start >= At(eh.FilterStart) && b.Start < At(eh.HandlerStart)) h.Add(e * 3 + 3);
            }
            b.Region = h.ToHashCode();
        }
    }

    void FindTracked()
    {
        tracked = body.Variables.Select(v => v.Type.RemovePinnedAndModifiers()?.ElementType is ElementType.I4 or ElementType.U4).ToArray();
        foreach (var i in body.Instructions)
            if (i.OpCode.Code is Code.Ldloca or Code.Ldloca_S && i.Operand is Local l) tracked[l.Index] = false;

        foreach (var b in blocks) b.Pure = IsPure(b);

        stateLocals = new();
        foreach (var b in blocks.Where(b => b.Pure && Last(b).OpCode.Code == Code.Switch))
            for (int i = b.Start; i < b.End; i++)
                if (body.Instructions[i].Operand is Local l && tracked[l.Index]) stateLocals.Add(l.Index);

        handlerWrites = new();
        foreach (var eh in body.ExceptionHandlers)
        {
            int from = body.Instructions.IndexOf(eh.HandlerStart);
            int to = eh.HandlerEnd == null ? body.Instructions.Count : body.Instructions.IndexOf(eh.HandlerEnd);
            for (int i = from; i < to; i++)
                if (body.Instructions[i] is { OpCode.Code: Code.Stloc, Operand: Local l }) handlerWrites.Add(l.Index);
        }
    }

    bool IsPure(Block b)
    {
        for (int i = b.Start; i < b.End; i++)
        {
            var ins = body.Instructions[i];
            switch (ins.OpCode.Code)
            {
                case Code.Nop or Code.Ldc_I4 or Code.Dup or Code.Pop or Code.Br or Code.Switch: break;
                case Code.Ldloc or Code.Stloc when tracked == null || tracked[((Local)ins.Operand).Index]: break;
                case var c when Folder.IsMath(c): break;
                default: return false;
            }
        }
        return true;
    }

    class Sim
    {
        public Val?[] Locals;
        public List<Val?> Stack = new();
        public int Under; // how far we dipped below what we knew about
        public int Low;
        public int Depth => Stack.Count - Under;

        public Val? Pop()
        {
            Low = Math.Min(Low, Depth - 1);
            if (Stack.Count == 0)
            {
                Under++;
                return null;
            }
            var v = Stack[^1];
            Stack.RemoveAt(Stack.Count - 1);
            return v;
        }
        public Sim Fork() => new() { Locals = (Val?[])Locals.Clone(), Stack = new(Stack), Under = Under, Low = Depth };
    }

    void Step(Sim s, Instruction ins)
    {
        var c = ins.OpCode.Code;
        switch (c)
        {
            case Code.Ldc_I4: s.Stack.Add(Val.I4((int)ins.Operand)); return;
            case Code.Ldloc:
                int li = ((Local)ins.Operand).Index;
                s.Stack.Add(tracked[li] ? s.Locals[li] : null);
                return;
            case Code.Stloc:
                int si = ((Local)ins.Operand).Index;
                var sv = s.Pop();
                if (tracked[si]) s.Locals[si] = sv is { Kind: ValKind.I4 } ? sv : null;
                return;
            case Code.Dup:
                if (s.Stack.Count > 0) s.Stack.Add(s.Stack[^1]);
                else
                {
                    s.Pop();
                    s.Stack.Add(null);
                    s.Stack.Add(null);
                }
                return;
        }
        if (Folder.IsMath(c))
        {
            if (Folder.IsUnary(c))
            {
                s.Stack.Add(Folder.Try(c, s.Pop()));
                return;
            }
            var r = s.Pop();
            var l = s.Pop();
            s.Stack.Add(Folder.Try(c, l, r));
            return;
        }
        ins.CalculateStackUsage(method.HasReturnType, out int push, out int pop);
        if (pop < 0) s.Stack.Clear();
        else for (int i = 0; i < pop; i++) s.Pop();
        for (int i = 0; i < push; i++) s.Stack.Add(null);
    }

    Block Next(Block b) => b.End < body.Instructions.Count ? blockAt[body.Instructions[b.End]] : null;

    List<Hop> Walk(Block b)
    {
        var s = new Sim { Locals = (Val?[])b.In.Clone() };
        for (int i = b.Start; i < b.End - 1; i++) Step(s, body.Instructions[i]);

        var last = Last(b);
        var outs = new List<Hop>();
        var flow = last.OpCode.FlowControl;

        if (flow is FlowControl.Return or FlowControl.Throw) return outs;
        if (last.OpCode.Code is Code.Leave)
        {
            foreach (int w in handlerWrites) s.Locals[w] = null;
            outs.Add(new Hop(blockAt[(Instruction)last.Operand], s.Locals, 0, null, null));
            return outs;
        }

        if (last.OpCode.Code == Code.Switch)
        {
            var v = s.Pop();
            var arms = (IList<Instruction>)last.Operand;
            if (v is { } known && b.Pure)
            {
                outs.Add(Thread(b, (uint)known.Bits < arms.Count ? blockAt[arms[(int)known.Bits]] : Next(b), s));
                return outs;
            }
            foreach (var a in arms) outs.Add(Thread(b, blockAt[a], s));
            outs.Add(Thread(b, Next(b), s));
            return outs;
        }
        if (flow == FlowControl.Cond_Branch)
        {
            var taken = blockAt[(Instruction)last.Operand];
            bool? go;
            if (last.OpCode.Code is Code.Brtrue or Code.Brfalse)
            {
                var v = s.Pop();
                go = v is { } x ? x.IsTrue == (last.OpCode.Code == Code.Brtrue) : null;
            }
            else
            {
                var r = s.Pop();
                var l = s.Pop();
                go = l is { } x && r is { } y ? Arith.Branch(last.OpCode.Code, x, y) : null;
            }
            if (go != null && foldBranches)
            {
                outs.Add(Thread(b, go.Value ? taken : Next(b), s));
                return outs;
            }
            outs.Add(Thread(b, Next(b), s));
            outs.Add(Thread(b, taken, s));
            return outs;
        }

        if (flow != FlowControl.Branch) Step(s, last);
        var to = flow == FlowControl.Branch ? blockAt[(Instruction)last.Operand] : Next(b);
        if (to != null) outs.Add(Thread(b, to, s));
        return outs;
    }

    // ride through state-only blocks until the switch tells us where we end up
    Hop Thread(Block from, Block to, Sim start)
    {
        var plain = new Hop(to, start.Locals, 0, null, null);
        if (to == null) return plain;

        var s = start.Fork();
        int depth = s.Depth, known = s.Stack.Count;
        var written = new HashSet<int>();
        var cur = to;
        Hop best = null;

        for (int n = 0; n < 12 && cur is { Pure: true } && cur.Region == from.Region; n++)
        {
            for (int i = cur.Start; i < cur.End; i++)
            {
                var ins = body.Instructions[i];
                if (ins.OpCode.Code is Code.Switch or Code.Br) break;
                if (ins is { OpCode.Code: Code.Stloc, Operand: Local l }) written.Add(l.Index);
                Step(s, ins);
            }

            var last = Last(cur);
            if (last.OpCode.Code != Code.Switch)
            {
                cur = last.OpCode.Code == Code.Br ? blockAt[(Instruction)last.Operand] : Next(cur);
                if (cur == to) break;
                continue;
            }

            if (s.Pop() is not { } pick) break;
            var arms = (IList<Instruction>)last.Operand;
            cur = (uint)pick.Bits < arms.Count ? blockAt[arms[(int)pick.Bits]] : Next(cur);
            if (cur == null) break;

            int popped = depth - s.Low;
            int keep = Math.Max(known - popped, 0);
            var pushed = s.Stack.Skip(keep).ToList();
            if (pushed.Any(p => p == null)) break;
            if (written.Any(w => s.Locals[w] == null)) break;
            best = new Hop(cur, (Val?[])s.Locals.Clone(), popped, pushed.Select(p => p.Value).ToList(), written.Select(w => (w, s.Locals[w].Value)).ToList());
            break;
        }
        return best ?? plain;
    }

    bool Rewrite()
    {
        bool changed = false;
        var il = body.Instructions;
        var edits = new List<(Block B, Action Do)>();

        foreach (var b in blocks)
        {
            if (b.In == null) continue;
            var outs = hops[b];
            var last = Last(b);
            var code = last.OpCode.Code;

            // state var reads become plain numbers
            var s = new Sim { Locals = (Val?[])b.In.Clone() };
            for (int i = b.Start; i < b.End; i++)
            {
                var ins = il[i];
                if (ins is { OpCode.Code: Code.Ldloc, Operand: Local l } && stateLocals.Contains(l.Index) && s.Locals[l.Index] is { } v)
                {
                    Step(s, ins);
                    ins.OpCode = OpCodes.Ldc_I4;
                    ins.Operand = v.Int;
                    changed = true;
                    continue;
                }
                Step(s, ins);
            }

            if (outs.Count == 0 || code == Code.Leave) continue;
            var next = Next(b);

            if (outs.Count == 1)
            {
                var h = outs[0];
                bool cond = last.OpCode.FlowControl == FlowControl.Cond_Branch;
                if (!cond && h.Stores == null) continue;
                edits.Add((b, () =>
                {
                    int at = il.IndexOf(last);
                    var extra = Glue(h);
                    if (cond)
                    {
                        int pops = code is Code.Switch or Code.Brtrue or Code.Brfalse ? 1 : 2;
                        last.OpCode = OpCodes.Pop;
                        last.Operand = null;
                        if (pops == 2) extra.Insert(0, OpCodes.Pop.ToInstruction());
                        Insert(il, at + 1, extra);
                    }
                    else if (code == Code.Br)
                    {
                        // keep the br object alive, someone might be jumping to it
                        last.OpCode = extra[0].OpCode;
                        last.Operand = extra[0].Operand;
                        extra.RemoveAt(0);
                        Insert(il, at + 1, extra);
                    }
                    else Insert(il, at + 1, extra);
                }));
                changed = true;
                continue;
            }

            if (outs.All(h => h.Stores == null)) continue;
            edits.Add((b, () =>
            {
                int at = il.IndexOf(last) + 1;
                var stubs = new List<Instruction>();
                if (code == Code.Switch)
                {
                    stubs.AddRange(outs[^1].Stores != null ? Glue(outs[^1]) : [OpCodes.Br.ToInstruction(headOf[next])]);
                    var arms = (IList<Instruction>)last.Operand;
                    var fresh = arms.ToArray();
                    for (int i = 0; i < fresh.Length; i++)
                    {
                        if (outs[i].Stores == null) continue;
                        var g = Glue(outs[i]);
                        fresh[i] = g[0];
                        stubs.AddRange(g);
                    }
                    last.Operand = fresh;
                }
                else
                {
                    stubs.AddRange(outs[0].Stores != null ? Glue(outs[0]) : [OpCodes.Br.ToInstruction(headOf[next])]);
                    if (outs[1].Stores != null)
                    {
                        var g = Glue(outs[1]);
                        last.Operand = g[0];
                        stubs.AddRange(g);
                    }
                }
                Insert(il, at, stubs);
            }));
            changed = true;
        }

        headOf = blocks.ToDictionary(b => b, b => il[b.Start]);
        foreach (var (_, go) in edits) go();
        return changed;
    }

    // unflattened blocks are still all over the place, lay em out in the order they run
    void Straighten()
    {
        Split();
        var il = body.Instructions;
        var chunks = blocks.ToDictionary(b => b, b => Enumerable.Range(b.Start, b.End - b.Start).Select(i => il[i]).ToList());
        foreach (var b in blocks)
            if (chunks[b][^1].OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw) && Next(b) is { } n)
                chunks[b].Add(OpCodes.Br.ToInstruction(il[n.Start]));

        // cant drag blocks in or out of a try, so only shuffle inside runs that share a region
        var bounds = body.ExceptionHandlers.SelectMany(e => new[] { e.TryStart, e.TryEnd, e.HandlerStart, e.HandlerEnd, e.FilterStart }).Where(x => x != null).ToHashSet();
        var order = new List<Block>();
        for (int i = 0; i < blocks.Count;)
        {
            int j = i + 1;
            while (j < blocks.Count && blocks[j].Region == blocks[i].Region && !bounds.Contains(il[blocks[j].Start])) j++;
            var run = blocks.GetRange(i, j - i);
            var left = run.ToHashSet();
            var later = new Stack<Block>();
            foreach (var b in Enumerable.Reverse(run)) later.Push(b);
            while (later.Count > 0)
            {
                var cur = later.Pop();
                while (cur != null && left.Remove(cur))
                {
                    order.Add(cur);
                    foreach (var x in chunks[cur])
                        if (x.OpCode.FlowControl == FlowControl.Cond_Branch && x.Operand is Instruction t && left.Contains(blockAt[t])) later.Push(blockAt[t]);
                    cur = chunks[cur][^1] is { OpCode.Code: Code.Br, Operand: Instruction to } ? blockAt[to] : null;
                }
            }
            i = j;
        }

        il.Clear();
        for (int i = 0; i < order.Count; i++)
        {
            var c = chunks[order[i]];
            var last = c[^1];
            if (last.OpCode.Code == Code.Br && i + 1 < order.Count && last.Operand == chunks[order[i + 1]][0])
            {
                // still might be a jump target on its own so nop it instead of dropping it
                last.OpCode = OpCodes.Nop;
                last.Operand = null;
            }
            foreach (var x in c) il.Add(x);
        }
    }

    Dictionary<Block, Instruction> headOf;

    List<Instruction> Glue(Hop h)
    {
        var r = new List<Instruction>();
        for (int i = 0; i < h.Popped; i++) r.Add(OpCodes.Pop.ToInstruction());
        foreach (var (l, v) in h.Stores ?? [])
        {
            r.Add(Instruction.CreateLdcI4(v.Int));
            r.Add(OpCodes.Stloc.ToInstruction(body.Variables[l]));
        }
        foreach (var v in h.Pushed ?? []) r.Add(Instruction.CreateLdcI4(v.Int));
        foreach (var i in r) if (i.IsLdcI4()) { i.Operand = i.GetLdcI4Value(); i.OpCode = OpCodes.Ldc_I4; }
        r.Add(OpCodes.Br.ToInstruction(headOf[h.To]));
        return r;
    }

    static void Insert(IList<Instruction> il, int at, List<Instruction> what)
    {
        foreach (var i in what) il.Insert(at++, i);
    }

    public static bool RemoveDead(MethodDef m)
    {
        var il = m.Body.Instructions;
        var idx = new Dictionary<Instruction, int>();
        for (int i = 0; i < il.Count; i++) idx[il[i]] = i;

        var live = new bool[il.Count];
        var work = new Stack<int>();
        var pendingEh = m.Body.ExceptionHandlers.ToList();
        work.Push(0);
        while (true)
        {
            while (work.Count > 0)
            {
                int i = work.Pop();
                if (i >= il.Count || live[i]) continue;
                live[i] = true;
                if (il[i].Operand is Instruction t) work.Push(idx[t]);
                if (il[i].Operand is IList<Instruction> ts) foreach (var x in ts) work.Push(idx[x]);
                if (il[i].OpCode.FlowControl is not (FlowControl.Branch or FlowControl.Return or FlowControl.Throw)) work.Push(i + 1);
            }
            foreach (var eh in pendingEh.ToList())
            {
                int a = idx[eh.TryStart], z = eh.TryEnd == null ? il.Count : idx[eh.TryEnd];
                if (!Enumerable.Range(a, z - a).Any(i => live[i])) continue;
                pendingEh.Remove(eh);
                work.Push(idx[eh.HandlerStart]);
                if (eh.FilterStart != null) work.Push(idx[eh.FilterStart]);
            }
            if (work.Count == 0) break;
        }

        // nops and jumps to the very next line are also trash
        var dead = new bool[il.Count];
        bool any = false;
        for (int i = 0; i < il.Count; i++)
        {
            if (!live[i]) dead[i] = true;
            else if (il[i].OpCode.Code == Code.Nop && i + 1 < il.Count && live[i + 1]) dead[i] = true;
            else if (il[i].OpCode.Code is Code.Br or Code.Br_S && i + 1 < il.Count && il[i].Operand == il[i + 1]) dead[i] = true;
            any |= dead[i];
        }
        if (!any) return false;

        Instruction Fwd(Instruction x)
        {
            if (x == null) return null;
            int i = idx[x];
            while (i < il.Count && dead[i]) i++;
            return i < il.Count ? il[i] : null;
        }

        foreach (var eh in m.Body.ExceptionHandlers.ToList())
        {
            if (pendingEh.Contains(eh))
            {
                m.Body.ExceptionHandlers.Remove(eh);
                continue;
            }
            eh.TryStart = Fwd(eh.TryStart);
            eh.TryEnd = Fwd(eh.TryEnd);
            eh.HandlerStart = Fwd(eh.HandlerStart);
            eh.HandlerEnd = Fwd(eh.HandlerEnd);
            eh.FilterStart = Fwd(eh.FilterStart);
        }
        for (int i = 0; i < il.Count; i++)
        {
            if (dead[i]) continue;
            if (il[i].Operand is Instruction t) il[i].Operand = Fwd(t);
            else if (il[i].Operand is IList<Instruction> ts) il[i].Operand = ts.Select(Fwd).ToArray();
        }
        var keep = il.Where((_, i) => !dead[i]).ToList();
        il.Clear();
        foreach (var x in keep) il.Add(x);
        return true;
    }
}
