using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace CodePiler.Core.Cleanup;

// decompiler habits that nobody actually has
partial class Polisher
{
    partial class Tidy
    {
        static readonly HashSet<string> linq = typeof(Enumerable).GetMethods(BindingFlags.Public | BindingFlags.Static).Select(m => m.Name)
            .Concat(["ForEach", "RemoveAll", "RemoveWhere", "Find", "FindAll", "FindIndex", "FindLast", "Exists", "TrueForAll"]).ToHashSet();

        // x.Where((Thing t) => ...) -> x.Where(t => ...), same deal for += handlers
        public override SyntaxNode VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax node)
        {
            bool safe = node.Parent switch
            {
                ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m } } } =>
                    linq.Contains(m.Name.Identifier.Text) && m.Name is IdentifierNameSyntax && m.Expression.ToString() != "Enumerable",
                AssignmentExpressionSyntax a => a.IsKind(SyntaxKind.AddAssignmentExpression),
                _ => false
            };
            node = (ParenthesizedLambdaExpressionSyntax)base.VisitParenthesizedLambdaExpression(node);
            var ps = node.ParameterList.Parameters;
            if (!safe || ps.Count == 0 || node.ReturnType != null || ps.Any(p => p.Type == null || p.Modifiers.Count > 0 || p.Default != null || p.AttributeLists.Count > 0)) return node;

            var bare = ps.Select(p => Parameter(p.Identifier.WithLeadingTrivia().WithTrailingTrivia())).ToList();
            if (bare.Count == 1)
                return SimpleLambdaExpression(node.AttributeLists, node.Modifiers, bare[0], node.ArrowToken.WithLeadingTrivia(SyntaxFactory.Space), node.Block, node.ExpressionBody).WithTriviaFrom(node);

            var commas = Enumerable.Repeat(Token(SyntaxKind.CommaToken).WithTrailingTrivia(SyntaxFactory.Space), bare.Count - 1);
            return node.WithParameterList(node.ParameterList.WithParameters(SeparatedList(bare, commas)));
        }

        // new List<int>(2) { 1, 2 }
        public override SyntaxNode VisitObjectCreationExpression(ObjectCreationExpressionSyntax node)
        {
            node = (ObjectCreationExpressionSyntax)base.VisitObjectCreationExpression(node);
            if (node.Initializer is not { RawKind: (int)SyntaxKind.CollectionInitializerExpression } init || node.ArgumentList?.Arguments.Count != 1) return node;
            if (node.Type is not GenericNameSyntax { Identifier.Text: "List" } || node.ArgumentList.Arguments[0].ToString() != init.Expressions.Count.ToString()) return node;
            return node.WithType(node.Type.WithTrailingTrivia(node.ArgumentList.GetTrailingTrivia())).WithArgumentList(null);
        }

        // string.Concat(str2: c, str0: a, str1: b) -> a + b + c
        public override SyntaxNode VisitInvocationExpression(InvocationExpressionSyntax node)
        {
            bool bare = node.Parent is ArgumentSyntax or EqualsValueClauseSyntax or ReturnStatementSyntax or AssignmentExpressionSyntax or ArrowExpressionClauseSyntax;
            node = (InvocationExpressionSyntax)base.VisitInvocationExpression(node);
            var args = node.ArgumentList.Arguments;
            if (node.Expression.ToString() != "string.Concat" || args.Count < 2 || !args.All(a => a.NameColon?.Name.ToString().StartsWith("str") == true && Plain(a.Expression))) return node;

            string text = string.Join(" + ", args.OrderBy(a => a.NameColon.Name.ToString(), StringComparer.Ordinal).Select(a => a.Expression.ToString()));
            return ParseExpression(bare ? text : $"({text})").WithTriviaFrom(node);
        }

        static bool Plain(ExpressionSyntax e) => e is LiteralExpressionSyntax or IdentifierNameSyntax or ThisExpressionSyntax || e is MemberAccessExpressionSyntax m && Plain(m.Expression);

        // T[] array = all; foreach (var x in array) -> foreach (var x in all)
        public override SyntaxNode VisitBlock(BlockSyntax node)
        {
            node = (BlockSyntax)base.VisitBlock(node);
            for (int i = node.Statements.Count - 2; i >= 0; i--)
            {
                if (node.Statements[i] is not LocalDeclarationStatementSyntax { Declaration: { Type: ArrayTypeSyntax, Variables: [{ Initializer.Value: IdentifierNameSyntax or MemberAccessExpressionSyntax } v] } } d) continue;
                if (node.Statements[i + 1] is not CommonForEachStatementSyntax f || f.Expression.ToString() != v.Identifier.Text || !Plain(v.Initializer.Value)) continue;
                if (node.DescendantTokens().Count(t => t.IsKind(SyntaxKind.IdentifierToken) && t.Text == v.Identifier.Text) != 2) continue;

                var loop = f.WithExpression(v.Initializer.Value.WithoutTrivia()).WithLeadingTrivia(d.GetLeadingTrivia());
                node = node.WithStatements(node.Statements.Replace(f, loop).RemoveAt(i));
            }
            return node;
        }

        // wpf adds these itself on build
        public override SyntaxNode VisitClassDeclaration(ClassDeclarationSyntax node)
        {
            node = (ClassDeclarationSyntax)base.VisitClassDeclaration(node);
            if (node.BaseList == null || !node.Modifiers.Any(SyntaxKind.PartialKeyword)) return node;
            var types = node.BaseList.Types;
            foreach (var t in types.Where(t => t.ToString() is "IComponentConnector" or "IStyleConnector" && types.Count > 1 && !node.Members.ToString().Contains(t + ".")).ToList())
                types = types.Remove(types.First(x => x.ToString() == t.ToString()));
            if (types.Count == node.BaseList.Types.Count) return node;
            var last = types.Last();
            return node.WithBaseList(node.BaseList.WithTypes(types.Replace(last, last.WithTrailingTrivia(node.BaseList.GetTrailingTrivia()))));
        }

        // the compiler writes a records Equals, only it can touch the backing fields
        public override SyntaxNode VisitRecordDeclaration(RecordDeclarationSyntax node)
        {
            node = (RecordDeclarationSyntax)base.VisitRecordDeclaration(node);
            var junk = node.Members.Where(m => m is MethodDeclarationSyntax { Identifier.Text: "Equals" or "GetHashCode" or "PrintMembers" } x && Generated(x)).ToList();
            if (junk.Count == 0) return node;
            return node.WithMembers(List(node.Members.Except(junk)));
        }

        static bool Generated(MethodDeclarationSyntax m)
        {
            string body = m.ToString();
            return body.Contains("BackingField") || body.Contains("(object)this == other || base.Equals(other);");
        }
    }

    static readonly string[] checkable = ["System.Runtime.CompilerServices", "System.Collections.Generic"];

    static readonly ILookup<string, string> known = new[] { typeof(object), typeof(HashSet<>), typeof(SortedDictionary<,>), typeof(Enumerable), typeof(System.Linq.Expressions.Expression) }
        .SelectMany(t => t.Assembly.GetExportedTypes())
        .Where(t => checkable.Contains(t.Namespace))
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.IsDefined(typeof(System.Runtime.CompilerServices.ExtensionAttribute), false)).Select(m => m.Name)
            .Append(t.Name.Split('`')[0]).Append(t.Name.Split('`')[0].Replace("Attribute", "")).Select(n => (t.Namespace, n)))
        .ToLookup(x => x.Namespace, x => x.n);

    static CompilationUnitSyntax DropUsings(CompilationUnitSyntax root)
    {
        var words = root.Members.Cast<SyntaxNode>().Concat(root.AttributeLists).SelectMany(m => m.DescendantTokens()).Where(t => t.IsKind(SyntaxKind.IdentifierToken)).Select(t => t.Text).ToHashSet();
        var keep = root.Usings.Where(u => !(u.Alias == null && u.StaticKeyword == default && checkable.Contains(u.Name?.ToString()) && !known[u.Name.ToString()].Any(words.Contains))).ToList();
        return keep.Count == root.Usings.Count ? root : root.WithUsings(List(keep));
    }
}
