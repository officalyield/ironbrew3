// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

/// <summary>
/// Source level macro expansion for the protection macros.
///
/// <code>
/// local render = IB_HOT_LOOP(function(frame)
///     for i = 1, #frame do ... end
/// end)
///
/// IB_NO_VIRTUALIZE(function() ... end)
/// IB_FAST_CALL(function() engine:Step() end)
/// IB_NO_FLATTEN(function() ... end)
/// IB_PROTECT_MORE(function() ... end)
/// </code>
///
/// The expansion keeps the original closure and prepends a call to a locally declared no-op with a
/// marker string as its argument. That call is a real call, so the Luau compiler keeps it, which
/// makes the marker visible to <see cref="Ironbrew3.Core.Obfuscator.Analysis.SelectiveVirtualization"/>
/// once the prototype has been lifted.
/// </summary>
internal static class MacroSystem
{
    public const string MarkerFunction = "__IB_PROTECTION_MARK__";

    public const string Prelude = "local function " + MarkerFunction + "(...) end;";

    private static bool _markersUsed;

    public static bool MarkersUsed => _markersUsed;

    public static void Reset() => _markersUsed = false;

    public static bool TryGetMarker(string macroName, out string marker)
    {
        marker = macroName switch
        {
            "IB_NO_VIRTUALIZE" => Ironbrew3.Core.Obfuscator.Analysis.SelectiveVirtualization.MarkerNoVirtualize,
            "IB_HOT_LOOP" => Ironbrew3.Core.Obfuscator.Analysis.SelectiveVirtualization.MarkerHotLoop,
            "IB_FAST_CALL" => Ironbrew3.Core.Obfuscator.Analysis.SelectiveVirtualization.MarkerFastCall,
            "IB_NO_FLATTEN" => Ironbrew3.Core.Obfuscator.Analysis.SelectiveVirtualization.MarkerNoFlatten,
            "IB_PROTECT_MORE" => Ironbrew3.Core.Obfuscator.Analysis.SelectiveVirtualization.MarkerProtectMore,
            _ => string.Empty
        };

        return marker.Length > 0;
    }

    /// <summary>
    /// Expands <c>MACRO(function ... end)</c> into the same closure with a marker call injected as
    /// its first statement.
    /// </summary>
    public static ExpressionSyntax Expand(string macroName, string marker, FunctionCallExpressionSyntax call)
    {
        var function = ExtractFunction(macroName, call);

        _markersUsed = true;

        var markerStatement = SyntaxFactory.ParseStatement($"{MarkerFunction}(\"{marker}\");");

        var body = function.Body;
        var statements = body.Statements.Insert(0, markerStatement);
        var markedBody = body.WithStatements(statements);

        return function.WithBody(markedBody);
    }

    private static AnonymousFunctionExpressionSyntax ExtractFunction(string macroName, FunctionCallExpressionSyntax call)
    {
        switch (call.Argument)
        {
            case ExpressionListFunctionArgumentSyntax { Expressions.Count: 1 } list
                when list.Expressions[0] is AnonymousFunctionExpressionSyntax direct:
                return direct;

            case ExpressionListFunctionArgumentSyntax { Expressions.Count: 1 } list
                when Unwrap(list.Expressions[0]) is AnonymousFunctionExpressionSyntax wrapped:
                return wrapped;

            default:
                throw new Exception($"{macroName} expects a single function expression, e.g. {macroName}(function() end)");
        }
    }

    private static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax parenthesized)
            expression = parenthesized.Expression;

        return expression;
    }
}
