// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;

using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.VirtualRewriters;

public class DeadVirtualRewriter : LuaSyntaxRewriter
{
    private static readonly List<IdentifierNameSyntax> _validIdentifiers;
    
    /// <summary>
    /// Rewrites dead virtuals.
    /// </summary>
    static DeadVirtualRewriter()
    {
        _validIdentifiers = new();
        
        var stringsList = new List<string>
        {
            "wrapClosure", "top", "pc", "open_upvalues", "generalized_iterators",
            "constants", "proto", "upvals", "stack", "instructions",
            "varargs", "inst", "enum", "auxValues", "OP_A", "OP_B", "OP_C", "OP_D",
            "bitwise_rshift", "bitwise_and", "character_set", "bitwise_lshift", "bitwise_xor",
            "protected_call", "table_move", "coro_resume", "table_unpack", "typeof", "table_create",
            "output", "table_pack", "exception", "mipairs", "mpairs", "coro_yield", "env", "math_floor",
            "string_gsub", "count", "to_number", "string_unpack", "coro_create", "string_char",
            "prototype_list", "constants_table", "position",
            "read_unsigned_integer", "read_integer", "read_byte", "math_abs", "bit_lib", "xor_tab",
            "ttisfunction", "string_byte", "ttisnumber", "to_string"
            
        };

        foreach (var @string in stringsList)
        {
            _validIdentifiers.Add(SyntaxFactory.IdentifierName(@string));
        }
    }

    public override SyntaxNode? VisitIdentifierName(IdentifierNameSyntax node) => _validIdentifiers[Ib3Random.GetInt32(_validIdentifiers.Count)];

    public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.StringLiteralExpression))
            return SyntaxFactory.LiteralExpression(SyntaxKind.NilLiteralExpression);

        return Ib3Random.GetInt32(7) switch
        {
            0 => SyntaxFactory.LiteralExpression(SyntaxKind.TrueLiteralExpression),
            1 => SyntaxFactory.LiteralExpression(SyntaxKind.FalseLiteralExpression),
            2 => SyntaxFactory.LiteralExpression(SyntaxKind.NilLiteralExpression),
            5 => node.IsKind(SyntaxKind.NumericalLiteralExpression) ? SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal((double)node.Token.Value! + Ib3Random.GetInt32(0, +256))) : base.VisitLiteralExpression(node),
            _ => base.VisitLiteralExpression(node)
        };
    }

    public override SyntaxNode VisitParenthesizedExpression(ParenthesizedExpressionSyntax node) => Visit(node.Expression);

    public override SyntaxNode? VisitUnaryExpression(UnaryExpressionSyntax node) => Ib3Random.GetInt32(4) == 2 ? SyntaxFactory.ParenthesizedExpression((ExpressionSyntax)Visit(node.Operand)) : base.VisitUnaryExpression(node);

    public override SyntaxNode? VisitElementAccessExpression(ElementAccessExpressionSyntax node)
    {
        // stupid check
        if (node.Parent! is AssignmentStatementSyntax or ExpressionStatementSyntax || node.Parent!.Parent is AssignmentStatementSyntax or ExpressionStatementSyntax)
            return base.VisitElementAccessExpression(node);
        
        return Ib3Random.GetInt32(7) switch
        {
            3 => SyntaxFactory.FunctionCallExpression((PrefixExpressionSyntax)Visit(node.Expression), SyntaxFactory.ExpressionListFunctionArgument(SyntaxFactory.SingletonSeparatedList(Visit(node.KeyExpression)))),
            2 => node.KeyExpression is not IdentifierNameSyntax ? SyntaxFactory.ElementAccessExpression((PrefixExpressionSyntax)Visit(node.Expression), _validIdentifiers[Ib3Random.GetInt32(_validIdentifiers.Count)])  : base.VisitElementAccessExpression(node),
            _ => base.VisitElementAccessExpression(node)
        };
    }

    public override SyntaxNode? VisitFunctionCallExpression(FunctionCallExpressionSyntax node)
    {
        // stupid check
        if (node.Parent! is AssignmentStatementSyntax or ExpressionStatementSyntax || node.Parent!.Parent is AssignmentStatementSyntax or ExpressionStatementSyntax)
            return base.VisitFunctionCallExpression(node);
        
        if (Visit(node.Argument) is not ExpressionListFunctionArgumentSyntax {Expressions.Count: > 0} exprList)
            return base.VisitFunctionCallExpression(node);

        return Ib3Random.GetInt32(5) == 3
            ? SyntaxFactory.ElementAccessExpression((PrefixExpressionSyntax)Visit(node.Expression), (ExpressionSyntax)Visit(exprList.Expressions[0]))
            : base.VisitFunctionCallExpression(node);
    }

    
    public override SyntaxNode? VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        return Ib3Random.GetInt32(8) switch
        {
            2 => SyntaxFactory.BinaryExpression(node.Kind(), (ExpressionSyntax)Visit(node.Right), node.OperatorToken, (ExpressionSyntax)Visit(node.Left)),
            3 => Visit(node.Left),
            4 => Visit(node.Right),
            _ => base.VisitBinaryExpression(node)
        };
    }

    public override SyntaxNode? VisitAssignmentStatement(AssignmentStatementSyntax node)
    {
        if (node.EqualsValues.Values.Count == 1 && Ib3Random.GetInt32(13) == 3)
        {
            // Todo : Check if _validIdentifiers is actually in the scope...
            return SyntaxFactory.LocalVariableDeclarationStatement(SyntaxFactory.SingletonSeparatedList(
                SyntaxFactory.LocalDeclarationName(
                    _validIdentifiers[Ib3Random.GetInt32(_validIdentifiers.Count)])));
        }
        

        return base.VisitAssignmentStatement(node);
    }

    public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
    {
        if (node.ElseClause is not null && Ib3Random.GetInt32(7) == 3)
            return SyntaxFactory.IfStatement((ExpressionSyntax)Visit(node.Condition), (StatementListSyntax)Visit(node.Body));

        if (node.ElseIfClauses.Count > 0 && Ib3Random.GetInt32(7) == 3)
            return SyntaxFactory.IfStatement((ExpressionSyntax)Visit(node.ElseIfClauses[0].Condition), (StatementListSyntax)Visit(node.ElseIfClauses[0].Body));

        return base.VisitIfStatement(node);
    }

    public override SyntaxNode? VisitTableConstructorExpression(TableConstructorExpressionSyntax node) => SyntaxFactory.TableConstructorExpression();
}