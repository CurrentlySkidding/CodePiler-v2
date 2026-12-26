using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace CodePiler.Core.Cleanup;

// last pass over the text so it reads like somebody typed it
partial class Polisher(ConvertOptions opt)
{
    [GeneratedRegex(@"^[ \t]*//IL_[0-9a-fA-F]{4}:.*\r?\n", RegexOptions.Multiline)]
    private static partial Regex IlNotes();

    // where T : [Nullable(1)] Thing isnt even legal
    [GeneratedRegex(@"(?<=[:,] )\[Nullable\((\d+|new byte\[\d*\] \{[^}]*\})\)\][ ]?")]
    private static partial Regex NullNotes();

    static readonly CSharpParseOptions parse = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);

    public static CompilationUnitSyntax Parse(string code) => (CompilationUnitSyntax)CSharpSyntaxTree.ParseText(code, parse).GetRoot();

    public string Clean(string code)
    {
        string eol = code.Contains("\r\n") ? "\r\n" : "\n";
        string result = NullNotes().Replace(IlNotes().Replace(code, ""), "");

        var root = Parse(result);
        // if it doesnt parse then dont make it worse
        if (HasErrors(root)) return code;

        root = (CompilationUnitSyntax)new Tidy().Visit(root);
        root = DropUsings(root);
        result = root.ToFullString();
        if (opt.FlattenIfs) result = Flatten(result, eol);
        result = Space(result, eol);

        return HasErrors(Parse(result)) ? code : result;
    }

    static bool HasErrors(SyntaxNode n) => n.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error);

    partial class Tidy : CSharpSyntaxRewriter
    {
        static readonly HashSet<string> noise = ["CompilerGenerated", "NullableContext", "Nullable", "AsyncStateMachine", "IteratorStateMachine", "DebuggerStepThrough", "DebuggerHidden"];

        public override SyntaxNode VisitAttributeList(AttributeListSyntax node)
        {
            var keep = node.Attributes.Where(a => !noise.Contains(a.Name.ToString().Split('.').Last())).ToList();
            if (keep.Count == node.Attributes.Count) return base.VisitAttributeList(node);
            return keep.Count == 0 ? null : node.WithAttributes(SeparatedList(keep));
        }

        // new Control[3] { a, b, c } -> new Control[] { a, b, c }
        public override SyntaxNode VisitArrayCreationExpression(ArrayCreationExpressionSyntax node)
        {
            node = (ArrayCreationExpressionSyntax)base.VisitArrayCreationExpression(node);
            var rank = node.Type.RankSpecifiers[0];
            if (node.Initializer == null || rank.Sizes.Count != 1 || rank.Sizes[0] is not LiteralExpressionSyntax) return node;
            var bare = rank.WithSizes(SingletonSeparatedList<ExpressionSyntax>(OmittedArraySizeExpression()));
            return node.WithType(node.Type.WithRankSpecifiers(node.Type.RankSpecifiers.Replace(rank, bare)));
        }

        // ((a != b) ? (x) : (y)) is a dead giveaway
        public override SyntaxNode VisitParenthesizedExpression(ParenthesizedExpressionSyntax node)
        {
            var inner = node.Expression;
            bool drop = node.Parent switch
            {
                EqualsValueClauseSyntax or ReturnStatementSyntax or ArgumentSyntax => true,
                AssignmentExpressionSyntax a => a.Right == node,
                ConditionalExpressionSyntax c => c.Condition == node
                    ? inner is BinaryExpressionSyntax or IsPatternExpressionSyntax
                    : inner is BinaryExpressionSyntax or PrefixUnaryExpressionSyntax,
                _ => false
            };
            var done = (ParenthesizedExpressionSyntax)base.VisitParenthesizedExpression(node);
            return drop ? done.Expression.WithTriviaFrom(done) : done;
        }

        // base.Controls.Add -> Controls.Add, unless base actually means something there
        public override SyntaxNode VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.Expression is not BaseExpressionSyntax || node.Name is not IdentifierNameSyntax id) return base.VisitMemberAccessExpression(node);
            string name = id.Identifier.Text;
            var type = node.FirstAncestorOrSelf<TypeDeclarationSyntax>();
            bool call = node.Parent is InvocationExpressionSyntax;
            if (type == null || call && name.StartsWith("On") || Members(type).Contains(name)) return node;

            var member = node.FirstAncestorOrSelf<MemberDeclarationSyntax>();
            bool clash = member != null && Declared(member).Contains(name);
            ExpressionSyntax neu = clash
                ? MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, ThisExpression(), id)
                : id;
            return neu.WithTriviaFrom(node);
        }

        readonly Dictionary<SyntaxNode, HashSet<string>> cache = new();

        HashSet<string> Members(TypeDeclarationSyntax t)
        {
            if (cache.TryGetValue(t, out var set)) return set;
            set = [t.Identifier.Text];
            foreach (var m in t.Members)
                switch (m)
                {
                    case MethodDeclarationSyntax x: set.Add(x.Identifier.Text); break;
                    case PropertyDeclarationSyntax x: set.Add(x.Identifier.Text); break;
                    case EventDeclarationSyntax x: set.Add(x.Identifier.Text); break;
                    case BaseTypeDeclarationSyntax x: set.Add(x.Identifier.Text); break;
                    case BaseFieldDeclarationSyntax x: foreach (var v in x.Declaration.Variables) set.Add(v.Identifier.Text); break;
                }
            return cache[t] = set;
        }

        HashSet<string> Declared(MemberDeclarationSyntax m)
        {
            if (cache.TryGetValue(m, out var set)) return set;
            return cache[m] = Names(m).ToHashSet();
        }

        public override SyntaxTrivia VisitTrivia(SyntaxTrivia trivia)
        {
            if (trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && trivia.ToString().StartsWith("//IL_")) return ElasticMarker;
            return base.VisitTrivia(trivia);
        }
    }

    internal static IEnumerable<string> Names(SyntaxNode n)
    {
        foreach (var x in n.DescendantNodesAndSelf())
            switch (x)
            {
                case VariableDeclaratorSyntax v: yield return v.Identifier.Text; break;
                case SingleVariableDesignationSyntax v: yield return v.Identifier.Text; break;
                case ParameterSyntax v: yield return v.Identifier.Text; break;
                case ForEachStatementSyntax v: yield return v.Identifier.Text; break;
                case CatchDeclarationSyntax v: yield return v.Identifier.Text; break;
                case LocalFunctionStatementSyntax v: yield return v.Identifier.Text; break;
                case FromClauseSyntax v: yield return v.Identifier.Text; break;
            }
    }

    // if (ok) { whole method } -> if (!ok) return;
    string Flatten(string code, string eol)
    {
        for (int round = 0; round < 4; round++)
        {
            var root = Parse(code);
            var edits = new List<(int From, int To, string Text)>();
            foreach (var m in root.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
            {
                if (m is not ConstructorDeclarationSyntax && !(m is MethodDeclarationSyntax md && (md.ReturnType.ToString() == "void" || md.ReturnType.ToString() == "Task" && md.Modifiers.Any(SyntaxKind.AsyncKeyword)))) continue;
                if (m.Body?.Statements.LastOrDefault() is not IfStatementSyntax { Else: null, Statement: BlockSyntax inner } last) continue;
                if (inner.Statements.Count < 4 || Flip(last.Condition) is not { } flipped) continue;
                if (inner.DescendantTokens().Any(t => t.Text.Contains('\n'))) continue; // multiline strings, moving those would change em

                var moving = inner.Statements.SelectMany(s => s is LocalDeclarationStatementSyntax d ? d.Declaration.Variables.Select(v => v.Identifier.Text) : []).Concat(Names(last.Condition)).ToHashSet();
                var elsewhere = Names(m).ToList();
                if (moving.Any(n => elsewhere.Count(e => e == n) > 1)) continue;

                string pad = Indent(code, last.SpanStart);
                string unit = opt.UseTabs ? "\t" : "    ";
                var body = code[inner.OpenBraceToken.Span.End..inner.CloseBraceToken.SpanStart].Replace("\r\n", "\n").Trim('\n', ' ', '\t').Split('\n');
                var lines = body.Select((l, i) => i == 0 ? pad + l.TrimStart() : l.StartsWith(unit) ? l[unit.Length..] : l);
                string text = $"if ({flipped}){eol}{pad}{{{eol}{pad}{unit}return;{eol}{pad}}}{eol}{eol}{string.Join(eol, lines.Select(l => l.TrimEnd()))}";
                edits.Add((last.SpanStart, last.Span.End, text));
            }
            if (edits.Count == 0) break;
            foreach (var (a, b, t) in edits.OrderByDescending(e => e.From)) code = code[..a] + t + code[b..];
        }
        return code;
    }

    static string Indent(string code, int at)
    {
        int s = code.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
        int e = s;
        while (e < code.Length && code[e] is ' ' or '\t') e++;
        return code[s..e];
    }

    static string Flip(ExpressionSyntax c)
    {
        switch (c)
        {
            case ParenthesizedExpressionSyntax p: return Flip(p.Expression);
            case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } n:
                return n.Operand is ParenthesizedExpressionSyntax inner ? inner.Expression.ToString() : n.Operand.ToString();
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.EqualsExpression): return $"{b.Left} != {b.Right}";
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.NotEqualsExpression): return $"{b.Left} == {b.Right}";
            case BinaryExpressionSyntax b when b.IsKind(SyntaxKind.LogicalAndExpression):
                return Flip(b.Left) is { } l && Flip(b.Right) is { } r ? $"{l} || {r}" : null;
            case IsPatternExpressionSyntax { Pattern: UnaryPatternSyntax u } i: return $"{i.Expression} is {u.Pattern}";
            case IsPatternExpressionSyntax { Pattern: DeclarationPatternSyntax or ConstantPatternSyntax } i: return $"{i.Expression} is not {i.Pattern}";
            case InvocationExpressionSyntax or IdentifierNameSyntax or MemberAccessExpressionSyntax: return "!" + c;
            default: return null;
        }
    }

    // blank lines where a person would put em
    static string Space(string code, string eol)
    {
        var root = Parse(code);
        var at = new HashSet<int>();
        foreach (var list in root.DescendantNodes().Select(n => n switch { BlockSyntax b => b.Statements, SwitchSectionSyntax s => s.Statements, _ => default }).Where(l => l.Count > 1))
        {
            for (int i = 1; i < list.Count; i++)
            {
                var prev = list[i - 1];
                var cur = list[i];
                bool gap = Chunky(prev) && !(cur is BreakStatementSyntax);
                gap |= cur is ReturnStatementSyntax && i >= 3;
                gap |= Chunky(cur) && prev is ExpressionStatementSyntax && i >= 2;
                gap |= prev is LocalDeclarationStatementSyntax && cur is ExpressionStatementSyntax && i >= 2 && list[i - 2] is LocalDeclarationStatementSyntax;
                if (gap && !cur.GetLeadingTrivia().ToString().Contains('\n')) at.Add(cur.FullSpan.Start);
            }
        }
        foreach (var type in root.DescendantNodes().OfType<TypeDeclarationSyntax>())
            for (int i = 1; i < type.Members.Count; i++)
                if ((type.Members[i] is BaseMethodDeclarationSyntax || type.Members[i - 1] is BaseMethodDeclarationSyntax) && !type.Members[i].GetLeadingTrivia().ToString().Contains('\n')) at.Add(type.Members[i].FullSpan.Start);
        if (root.Usings.Count > 0 && root.Members.FirstOrDefault() is { } first && root.AttributeLists.Count == 0 && !first.GetLeadingTrivia().ToString().Contains('\n')) at.Add(first.FullSpan.Start);
        foreach (int p in at.OrderByDescending(x => x)) code = code.Insert(p, eol);
        return code;
    }

    static bool Chunky(StatementSyntax s) => s is IfStatementSyntax or ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax
        or TryStatementSyntax or SwitchStatementSyntax or LockStatementSyntax or UsingStatementSyntax or LocalFunctionStatementSyntax;
}
