// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details.

using System.Globalization;
using System.Text;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

/// <summary>
/// Rewrites every string literal into its decimal byte-escape form
/// (<c>"Luraph"</c> -&gt; <c>"\76\117\114\97\112\104"</c>).
///
/// The anti-tamper prologue is attached after the string encryption pass and after every AST rewriter,
/// so its literals used to ship verbatim: probe names, host API names and reference-brand markers
/// ("Luraph", "AntiEnvFolder", ...) were readable in an otherwise unreadable file. Escaping keeps the
/// exact byte values while leaving no readable word in the source.
/// </summary>
internal class StringLiteralEscaper : LuaSyntaxRewriter
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);

    internal static string Escape(string value)
    {
        var bytes = LuaEncoding.GetBytes(value);
        var builder = new StringBuilder(bytes.Length * 4 + 2);
        builder.Append('"');

        foreach (var b in bytes)
        {
            /* Three digits always: \1 followed by a digit would otherwise be read as one escape. */
            builder.Append('\\').Append(b.ToString("D3", CultureInfo.InvariantCulture));
        }

        builder.Append('"');
        return builder.ToString();
    }

    public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (!node.IsKind(SyntaxKind.StringLiteralExpression))
            return base.VisitLiteralExpression(node);

        return SyntaxFactory.ParseExpression(Escape(node.Token.ValueText));
    }

    public static SyntaxNode Apply(SyntaxNode node) => new StringLiteralEscaper().Visit(node) ?? node;
}

/// <summary>
/// Renders integer literals as hex or binary with Luau digit separators, so the constant pool does not
/// read as a column of plain decimal integers. Values are bit-identical: every rewrite only changes the
/// notation (<c>195</c> -&gt; <c>0b1100_0011</c>), never the number.
/// </summary>
internal class NumericStyleRewriter : LuaSyntaxRewriter
{
    /// <summary>Long byte tables are data, not code: converting them only grows the file.</summary>
    private const int DataTableThreshold = 32;

    private static string Group(string digits, int size)
    {
        if (digits.Length <= size)
            return digits;

        var builder = new StringBuilder(digits.Length + digits.Length / size);
        for (var i = 0; i < digits.Length; i++)
        {
            if (i > 0 && (digits.Length - i) % size == 0)
                builder.Append('_');
            builder.Append(digits[i]);
        }

        return builder.ToString();
    }

    private static string? Render(double value)
    {
        if (value is >= -0xFFFFFFFF and <= 0xFFFFFFFF && Math.Floor(value) == value)
        {
            var negative = value < 0;
            var magnitude = (uint)Math.Abs(value);

            if (magnitude == 0)
                return null;

            string literal;

            switch (Ib3Random.GetInt32(0, 2))
            {
                case 0:
                    literal = "0x" + Group(magnitude.ToString("X", CultureInfo.InvariantCulture),
                        Ib3Random.GetInt32(0, 2) == 0 ? 4 : 2);
                    break;
                default:
                    var bits = Convert.ToString(magnitude, 2);
                    literal = "0b" + Group(bits, Ib3Random.GetInt32(0, 2) == 0 ? 8 : 4);
                    break;
            }

            return negative ? "-" + literal : literal;
        }

        /* Small non-integers keep their notation; an exponent form would round-trip identically but
           buys nothing and complicates reading diffs of a failing build. */
        return null;
    }

    public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (!node.IsKind(SyntaxKind.NumericalLiteralExpression))
            return base.VisitLiteralExpression(node);

        if (node.Token.Value is not double value)
            return base.VisitLiteralExpression(node);

        if (node.Parent is UnkeyedTableFieldSyntax { Parent: TableConstructorExpressionSyntax table } &&
            table.Fields.Count > DataTableThreshold)
            return base.VisitLiteralExpression(node);

        if (Render(value) is not { } rendered)
            return base.VisitLiteralExpression(node);

        return SyntaxFactory.ParseExpression(rendered);
    }

    public static SyntaxNode Apply(SyntaxNode node) => new NumericStyleRewriter().Visit(node) ?? node;
}
