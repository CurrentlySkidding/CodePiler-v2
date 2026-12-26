using System.Text;
using Microsoft.CodeAnalysis.CSharp;

namespace CodePiler;

static class CodeColors
{
    // building rtf by hand is ugly but SelectionColor on 5k lines takes forever
    public static void Show(RichTextBox box, string code, bool csharp)
    {
        if (!csharp || code.Length > 300_000)
        {
            box.Text = code;
            return;
        }

        var sb = new StringBuilder(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Consolas;}}{\colortbl;\red0\green0\blue0;\red0\green0\blue255;\red163\green21\blue21;\red0\green128\blue0;}\f0\fs19 ");
        foreach (var t in SyntaxFactory.ParseTokens(code))
        {
            foreach (var x in t.LeadingTrivia) Put(sb, x.ToFullString(), Comment(x.Kind()) ? 4 : 1);
            int color = t.IsKeyword() || SyntaxFacts.IsContextualKeyword(t.Kind()) || t.Text is "var" or "async" or "await" or "partial" or "yield" ? 2
                : t.Kind() is SyntaxKind.StringLiteralToken or SyntaxKind.CharacterLiteralToken or SyntaxKind.InterpolatedStringToken ? 3 : 1;
            Put(sb, t.Text, color);
            foreach (var x in t.TrailingTrivia) Put(sb, x.ToFullString(), Comment(x.Kind()) ? 4 : 1);
        }
        sb.Append('}');
        box.Rtf = sb.ToString();
    }

    static bool Comment(SyntaxKind k) => k is SyntaxKind.SingleLineCommentTrivia or SyntaxKind.MultiLineCommentTrivia or SyntaxKind.SingleLineDocumentationCommentTrivia;

    static void Put(StringBuilder sb, string s, int color)
    {
        if (s.Length == 0) return;
        sb.Append(@"\cf").Append(color).Append(' ');
        foreach (char c in s)
        {
            if (c is '\\' or '{' or '}') sb.Append('\\').Append(c);
            else if (c == '\n') sb.Append("\\par\n");
            else if (c == '\t') sb.Append(@"\tab ");
            else if (c == '\r') { }
            else if (c > 127) sb.Append(@"\u").Append((short)c).Append('?');
            else sb.Append(c);
        }
    }
}
