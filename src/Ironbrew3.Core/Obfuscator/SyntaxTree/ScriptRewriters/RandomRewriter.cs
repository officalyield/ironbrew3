// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using Ironbrew3.Core;

using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

using static Loretta.CodeAnalysis.Lua.SyntaxFactory;

public class RandomRewriter : LuaSyntaxRewriter
{
    public override SyntaxNode VisitStatementList(StatementListSyntax node)
    {
        var statements = VisitList(node.Statements);
        var newStatements = new List<StatementSyntax>();

        var vars = GetVariables(statements).OrderBy(item => Ib3Random.GetInt32(10000));

        var localNames = vars.Select(LocalDeclarationName).ToList();

        if (localNames.Count > 0)
        {
            newStatements.Add(
                LocalVariableDeclarationStatement(
                    SeparatedList(localNames)
                )
            );
        }

        var check = false;
        foreach (var statement in statements)
        {
            if (check)
            {
                continue;
            }

            var inStatement = statement;
            if (statement is LocalVariableDeclarationStatementSyntax ||
                statement is LocalFunctionDeclarationStatementSyntax)
            {
                inStatement = DelocalizeStatement(statement);
            
            } else if (statement is WhileStatementSyntax stat)
            {
                // Add so it randomly changes and never changes the main loop/dispatch (performance in mind)
                // idk how repeat performs vs while.
                inStatement = (StatementSyntax)Visit(stat)!;
            }

            if (statement is ReturnStatementSyntax syntax)
            {
                if (syntax.Parent?.Parent is CompilationUnitSyntax
                    || syntax.Parent?.Parent?.Parent is CompilationUnitSyntax)
                {
                    if (syntax.Expressions[0] is FunctionCallExpressionSyntax)
                    {
                        newStatements.Add(inStatement);
                        continue;
                    }
                }
                
            }

            var chc = Ib3Random.GetInt32(0, 10);
            switch (chc)
            {
                // TODO: ADD MORE
                /*case (0):
                {
                    // wrap in do end
                    // move do wrapper in the dostatementrewriter pls (just appened the statementlist to the new statements)
                    newStatements.Add(DoStatement(StatementList(inStatement)));
                    break;
                }*/

                default:
                {
                    newStatements.Add(inStatement);
                    break;
                }
            }
        }

        return StatementList(newStatements).NormalizeWhitespace();
    }

    public override SyntaxNode? VisitIfStatement(IfStatementSyntax node)
        // Will support elseifs and else clauses in the future
        // but they can lower the speed of the code
    {
        var condition = node.Condition;
        if (Ib3Random.GetInt32(50) == 0)
        {
            condition = ParenthesizedExpression(condition);
        }

        var chc = Ib3Random.GetInt32(5);
        switch (chc)
        {
            // TODO: add more types
            case 0:
            {
                if (node.ElseClause is null && node.ElseIfClauses.Count == 0)
                {
                    //var statements = node.Body.AddStatements(BreakStatement());
                    //return WhileStatement(condition, statements).NormalizeWhitespace();
                }

                break;
            }
            case 1:
            {
                if (node.ElseClause is null)
                {
                    // reverse the condition
                    chc = Ib3Random.GetInt32(3);
                    switch (chc)
                    {
                        case 1:
                        {
                            // TODO: Rewrite the elseif conditions
                            break;
                        }
                    }
                }

                break;
            }
            // can be added
            case 99:
            {
                // turn the conditions into a function
                condition = AnonymousFunctionExpression(ParameterList(),
                    StatementList(ReturnStatement(SingletonSeparatedList<ExpressionSyntax>(condition))));
                condition = ParenthesizedExpression(condition);
                condition = FunctionCallExpression((PrefixExpressionSyntax)condition, ExpressionListFunctionArgument());
                return IfStatement(condition, node.Body, node.ElseIfClauses, node.ElseClause).NormalizeWhitespace();

                // maybe add some conditions as an argument
            }
        }

        return base.VisitIfStatement(node);
    }

    public override SyntaxNode VisitBinaryExpression(BinaryExpressionSyntax node)
    {
        var left = node.Left;
        var right = node.Right;


        var pwrap = Ib3Random.GetInt32(5) == 0;

        if (pwrap)
        {
            ParenthesizedExpression(left);
        }

        ParenthesizedExpression(right);

        var opToken = node.OperatorToken;
        switch (opToken.Kind())
        {
            case SyntaxKind.EqualsEqualsToken:
            {
                node = BinaryExpression(SyntaxKind.NotEqualsExpression, left, Token(SyntaxKind.TildeEqualsToken),
                    right);

                return UnaryExpression(SyntaxKind.LogicalNotExpression, Token(SyntaxKind.NotKeyword),
                    ParenthesizedExpression(node)).NormalizeWhitespace();
            }

            case SyntaxKind.TildeEqualsToken:
            {
                node = BinaryExpression(SyntaxKind.EqualsExpression, left, Token(SyntaxKind.EqualsEqualsToken), right);

                return UnaryExpression(SyntaxKind.LogicalNotExpression, Token(SyntaxKind.NotKeyword),
                    ParenthesizedExpression(node)).NormalizeWhitespace();
            }

            case SyntaxKind.GreaterThanEqualsToken:
            {
                var chc = Ib3Random.GetInt32(2);
                switch (chc)
                {
                    case (0):
                    {
                        // a >= b --> (a > b or a == b)
                        var a = BinaryExpression(SyntaxKind.GreaterThanExpression, left,
                            Token(SyntaxKind.GreaterThanToken), right);
                        var b = BinaryExpression(SyntaxKind.EqualsExpression, left, Token(SyntaxKind.EqualsEqualsToken),
                            right);
                        // order can be shuffled

                        return BinaryExpression(SyntaxKind.ExclusiveOrExpression, a, Token(SyntaxKind.OrKeyword), b)
                            .NormalizeWhitespace();
                    }
                    case (1):
                    {
                        // a >= b --> not (a < b)
                        node = BinaryExpression(SyntaxKind.LessThanExpression, left, Token(SyntaxKind.LessThanToken),
                            right);
                        return UnaryExpression(SyntaxKind.LogicalNotExpression, Token(SyntaxKind.NotKeyword),
                            ParenthesizedExpression(node)).NormalizeWhitespace();
                    }
                }

                break;
            }

            case SyntaxKind.LessThanEqualsToken:
            {
                var chc = Ib3Random.GetInt32(2);
                switch (chc)
                {
                    case (0):
                    {
                        // a <= b --> (a < b or a == b)
                        var a = BinaryExpression(SyntaxKind.LessThanExpression, left, Token(SyntaxKind.LessThanToken),
                            right);
                        var b = BinaryExpression(SyntaxKind.EqualsExpression, left, Token(SyntaxKind.EqualsEqualsToken),
                            right);
                        // order can be shuffled

                        return BinaryExpression(SyntaxKind.ExclusiveOrExpression, a, Token(SyntaxKind.OrKeyword), b)
                            .NormalizeWhitespace();
                    }
                    case (1):
                    {
                        // a <= b --> not (a > b)
                        node = BinaryExpression(SyntaxKind.GreaterThanExpression, left,
                            Token(SyntaxKind.GreaterThanToken), right);
                        return UnaryExpression(SyntaxKind.LogicalNotExpression, Token(SyntaxKind.NotKeyword),
                            ParenthesizedExpression(node)).NormalizeWhitespace();
                    }
                }

                break;
            }
        }

        return node.NormalizeWhitespace();
    }

    public override SyntaxNode? VisitWhileStatement(WhileStatementSyntax node)
    {
        // Turns the while statement into a repeat statement
        if (Ib3Random.GetInt32(0, 4) != 0) return base.VisitWhileStatement(node);
        
        var node1 = (StatementListSyntax)Visit(node.Body);
        var condition = (ExpressionSyntax)Visit(node.Condition);
        var body = node1.Update(node1.Statements.Insert(0, IfStatement(
            UnaryExpression(SyntaxKind.LogicalNotExpression, Token(SyntaxKind.NotKeyword), ParenthesizedExpression(condition)),
            StatementList(new List<StatementSyntax> { BreakStatement() }))
        ));

        return RepeatUntilStatement(
            body,
            LiteralExpression(SyntaxKind.FalseLiteralExpression)).NormalizeWhitespace();
    }

    private static List<string> GetVariables(SyntaxList<StatementSyntax> statements)
    {
        var usedVariables = new List<string>();

        foreach (var statement in statements)
        {
            switch (statement)
            {
                case LocalVariableDeclarationStatementSyntax loc:
                {
                    foreach (var var in loc.Names.Where(var => !usedVariables.Contains(var.Name)))
                    {
                        usedVariables.Add(var.Name);
                    }

                    break;
                }
                case LocalFunctionDeclarationStatementSyntax func:
                    if (!usedVariables.Contains(func.Name.Name))
                    {
                        usedVariables.Add(func.Name.Name);
                    }

                    break;
            }
        }

        return usedVariables;
    }

    private static StatementSyntax DelocalizeStatement(StatementSyntax statement)
    {
        switch (statement)
        {
            case LocalVariableDeclarationStatementSyntax localDecl:
            {
                var names = localDecl.Names.Select(name => IdentifierName(name.Name)).ToList();

                return AssignmentStatement(
                    SeparatedList<PrefixExpressionSyntax>(names),
                    localDecl.EqualsValues ??
                    EqualsValuesClause(
                        SingletonSeparatedList<ExpressionSyntax>(LiteralExpression(SyntaxKind.NilLiteralExpression))));
            }
            case LocalFunctionDeclarationStatementSyntax localFunc:
            {
                var identifierName = IdentifierName(localFunc.Name.Name);

                var newAssignment = AssignmentStatement(
                    SeparatedList<PrefixExpressionSyntax>(new[] { identifierName }),
                    SeparatedList<ExpressionSyntax>(new[]
                        { AnonymousFunctionExpression(localFunc.Parameters, localFunc.Body) })
                );

                return newAssignment;
            }
        }

        return statement;
    }
    
    //  new ControlFlowRewriter().Visit(tree.GetRoot())
}