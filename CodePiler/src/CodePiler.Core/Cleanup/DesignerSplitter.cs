using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace CodePiler.Core.Cleanup;

// pulls InitializeComponent and the controls out to X.Designer.cs so vs can open the form designer
static class DesignerSplitter
{
    public static (string Main, string Designer)? Split(string code)
    {
        var root = Polisher.Parse(code);
        var cls = root.DescendantNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault(c => c.Parent is BaseNamespaceDeclarationSyntax or CompilationUnitSyntax && Init(c) != null);
        if (cls == null || cls.BaseList == null || cls.BaseList.Types.Any(t => t.ToString().Contains("IComponentConnector"))) return null;

        var init = Init(cls);
        var assigned = init.Body.DescendantNodes().OfType<AssignmentExpressionSyntax>().Select(a => Left(a.Left)).Where(x => x != null).ToHashSet();
        if (assigned.Count == 0 && !init.Body.ToString().Contains("AutoScale")) return null;

        var move = new List<MemberDeclarationSyntax>();
        var fieldNames = new HashSet<string>();
        foreach (var f in cls.Members.OfType<FieldDeclarationSyntax>())
        {
            var v = f.Declaration.Variables;
            if (v.Count != 1 || f.Modifiers.Any(SyntaxKind.StaticKeyword) || v[0].Initializer is { Value: not LiteralExpressionSyntax }) continue;
            string n = v[0].Identifier.Text;
            if (!assigned.Contains(n) && n != "components") continue;
            fieldNames.Add(n);
            move.Add(f);
        }
        var dispose = cls.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "Dispose" && m.ParameterList.Parameters.Count == 1 && m.Body?.ToString().Contains("components") == true);

        var allFields = cls.Members.OfType<FieldDeclarationSyntax>().SelectMany(f => f.Declaration.Variables).Select(v => v.Identifier.Text).ToHashSet();
        var methods = cls.Members.OfType<MethodDeclarationSyntax>().GroupBy(m => m.Identifier.Text).ToDictionary(g => g.Key, g => g.First());
        var newInit = (MethodDeclarationSyntax)new Thisify(allFields, methods, Polisher.Names(init).ToHashSet()).Visit(init);

        // same order vs uses: components, Dispose, InitializeComponent, controls
        var ordered = new List<MemberDeclarationSyntax>();
        ordered.AddRange(move.Where(f => ((FieldDeclarationSyntax)f).Declaration.Variables[0].Identifier.Text == "components"));
        if (dispose != null) ordered.Add(dispose);
        ordered.Add(newInit);
        ordered.AddRange(move.Where(f => !ordered.Contains(f)));

        string eol = code.Contains("\r\n") ? "\r\n" : "\n";
        var gap = EndOfLine(eol);
        ordered = ordered.Select((m, i) => m.WithLeadingTrivia(Trim(m.GetLeadingTrivia()).InsertRange(0, i == 0 || m is FieldDeclarationSyntax && ordered[i - 1] is FieldDeclarationSyntax ? [] : new[] { gap }))).ToList();

        var part = cls.WithMembers(List(ordered)).WithBaseList(null).WithAttributeLists(default).WithConstraintClauses(default);
        part = part.WithIdentifier(part.Identifier.WithTrailingTrivia(gap));
        part = part.WithModifiers(TokenList(Token(SyntaxKind.PartialKeyword).WithLeadingTrivia(cls.GetLeadingTrivia().Where(t => t.IsKind(SyntaxKind.WhitespaceTrivia))).WithTrailingTrivia(Space)));
        part = part.WithKeyword(part.Keyword.WithLeadingTrivia());

        var gone = move.Concat(dispose != null ? [dispose, init] : new MemberDeclarationSyntax[] { init }).ToList();
        var rest = cls.RemoveNodes(gone, SyntaxRemoveOptions.KeepNoTrivia);
        if (!cls.Modifiers.Any(SyntaxKind.PartialKeyword))
        {
            var partial = Token(SyntaxKind.PartialKeyword).WithTrailingTrivia(Space);
            rest = rest.Modifiers.Count == 0
                ? rest.WithKeyword(rest.Keyword.WithLeadingTrivia()).WithModifiers(TokenList(partial.WithLeadingTrivia(rest.Keyword.LeadingTrivia)))
                : rest.AddModifiers(partial);
        }
        if (rest.Members.Count > 0)
        {
            var first = rest.Members[0];
            rest = rest.ReplaceNode(first, first.WithLeadingTrivia(Trim(first.GetLeadingTrivia())));
        }

        string main = root.ReplaceNode(cls, rest).ToFullString();

        // other types in the file stay put
        var solo = root.ReplaceNode(cls, part.WithAdditionalAnnotations(new SyntaxAnnotation("keep")));
        var kept = solo.GetAnnotatedNodes("keep").First();
        var others = kept.Parent.ChildNodes().Where(n => n is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax && n != kept).ToList();
        solo = solo.RemoveNodes(others, SyntaxRemoveOptions.KeepNoTrivia).WithAttributeLists(default);
        return (main, solo.ToFullString());
    }

    static SyntaxTriviaList Trim(SyntaxTriviaList l)
    {
        int i = 0;
        while (i < l.Count && l[i].IsKind(SyntaxKind.EndOfLineTrivia)) i++;
        return TriviaList(l.Skip(i));
    }

    static MethodDeclarationSyntax Init(ClassDeclarationSyntax c) =>
        c.Members.OfType<MethodDeclarationSyntax>().FirstOrDefault(m => m.Identifier.Text == "InitializeComponent" && m.ParameterList.Parameters.Count == 0 && m.Body != null);

    static string Left(ExpressionSyntax e) => e switch
    {
        IdentifierNameSyntax i => i.Identifier.Text,
        MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } m => m.Name.Identifier.Text,
        _ => null
    };

    // the designer parser is picky, wants this. on everything and real delegates
    class Thisify(HashSet<string> fields, Dictionary<string, MethodDeclarationSyntax> methods, HashSet<string> locals) : CSharpSyntaxRewriter
    {
        static readonly HashSet<string> inherited = ["SuspendLayout", "ResumeLayout", "PerformLayout", "Controls"];

        static ExpressionSyntax This(string n) => MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, ThisExpression(), IdentifierName(n));

        public override SyntaxNode VisitIdentifierName(IdentifierNameSyntax node)
        {
            string n = node.Identifier.Text;
            if (locals.Contains(n) || node.Parent is MemberAccessExpressionSyntax ma && ma.Name == node || node.Parent is QualifiedNameSyntax or NameColonSyntax or NameEqualsSyntax) return node;
            if (node.Parent is ObjectCreationExpressionSyntax or VariableDeclarationSyntax or CastExpressionSyntax or ArrayTypeSyntax or TypeOfExpressionSyntax) return node;
            bool target = node.Parent is AssignmentExpressionSyntax a && a.Left == node;
            if (target && node.Parent.Parent is InitializerExpressionSyntax) return node;
            return fields.Contains(n) || methods.ContainsKey(n) || target || inherited.Contains(n) ? This(n).WithTriviaFrom(node) : node;
        }

        public override SyntaxNode VisitAssignmentExpression(AssignmentExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.AddAssignmentExpression))
            {
                string h = Left(node.Right);
                if (h != null && methods.TryGetValue(h, out var m) && m.ParameterList.Parameters.Count == 2)
                {
                    string arg = m.ParameterList.Parameters[1].Type?.ToString() ?? "";
                    string del = arg == "EventArgs" ? "System.EventHandler" : arg.EndsWith("EventArgs") ? arg[..^4] + "Handler" : null;
                    if (del != null)
                        return node.WithLeft((ExpressionSyntax)Visit(node.Left)).WithRight(ParseExpression($"new {del}(this.{h})"));
                }
            }
            return base.VisitAssignmentExpression(node);
        }
    }
}
