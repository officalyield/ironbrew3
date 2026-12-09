// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;

internal class LiteralStringCollector : LuaSyntaxRewriter
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    private int _stringIndex = 0;
    private readonly Dictionary<string, int> _literalStrings;

    private LiteralStringCollector()
    {
        _literalStrings = new Dictionary<string, int>();
    }
    

    public override SyntaxNode? VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        
        // if the string is '#', pass
        if (node.IsKind(SyntaxKind.StringLiteralExpression) && node.Token.ValueText == "#") 
            return base.VisitLiteralExpression(node);
        
        int index;
        if (_literalStrings.TryGetValue(node.Token.ValueText, out var value))
        {
            index = value;
        } else if (node.IsKind(SyntaxKind.StringLiteralExpression))
        {
            index = _stringIndex++;
            _literalStrings.Add(node.Token.ValueText, index);
        }
        else return node;
        
        
        //base.VisitLiteralExpression(node);
        return (ExpressionSyntax)SyntaxFactory.IdentifierName($"STRING_INDEX_{index}");
    }
    
    public static (ImmutableDictionary<string, int>, SyntaxNode) Collect(SyntaxNode node)
    {
        var collector = new LiteralStringCollector();
        var newNode = collector.Visit(node);

        return (collector._literalStrings.ToImmutableDictionary(), newNode);
    }
}

internal class LiteralNumberRewriter : LuaSyntaxRewriter
{
    private int _numberIndex = 0;
    private readonly List<double> _varargNumbers = [];
    /// <summary>Name of the local table that holds the packed numbers.</summary>
    public const string NumbersTableName = "__IB_NUMS";

    private LiteralNumberRewriter()
    {
        for (var i = 0; i < Ib3Random.GetInt32(10, 20); i++)
        {
            _varargNumbers.Add(Ib3Random.GetInt32(-2147483647, 2147483647));
        }
    }

    public override SyntaxNode? VisitStatementList(StatementListSyntax node)
    {
        if (node.Parent is CompilationUnitSyntax)
            return base.VisitStatementList(node);
        else
            return node;
    }

    public override ExpressionSyntax VisitLiteralExpression(LiteralExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.NumericalLiteralExpression) && node.Token.Value is double)
        {
            var index = Ib3Random.GetInt32(0, _varargNumbers.Count);
            var value = _varargNumbers[index];
            /* The numbers live in a local table declared once at the top of the wrapper body.
               Reading them straight out of `...` (the previous `({...})[i]` form) broke as soon as
               any later rewriter moved the expression into a nested function: there `...` is that
               function's varargs, not the wrapper's, so the index produced nil and every consumer
               died with an arithmetic error on nil. */
            var indexExpression = SyntaxFactory.ElementAccessExpression(
                SyntaxFactory.IdentifierName(NumbersTableName),
                SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(index + 1))
            );

            switch (Ib3Random.GetInt32(0, 2))
            {
                // Todo add different index cases
                default:
                    double newVal;
                    if (value < (double)node.Token.Value)
                    {
                        newVal = (double)node.Token.Value - value;
                        return SyntaxFactory.ParenthesizedExpression(SyntaxFactory.BinaryExpression(SyntaxKind.AddExpression, indexExpression,
                            SyntaxFactory.Token(SyntaxKind.PlusToken),
                            SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                                SyntaxFactory.Literal(newVal))));
                    }
                    else
                    {
                        newVal = value - (double)node.Token.Value;
                        return SyntaxFactory.ParenthesizedExpression(SyntaxFactory.BinaryExpression(SyntaxKind.SubtractExpression, indexExpression,
                            SyntaxFactory.Token(SyntaxKind.MinusToken),
                            SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression,
                                SyntaxFactory.Literal(newVal))));
                    }

                    break;
                    
            }
        }
        else return node;
    }
    
    public static (ImmutableArray<double>, SyntaxNode) Collect(SyntaxNode node)
    {
        var collector = new LiteralNumberRewriter();
        var newNode = collector.Visit(node);

        return ([..collector._varargNumbers], newNode);
    }
}

internal class StringThing : LuaSyntaxRewriter
{
    private readonly Dictionary<int, (int, int, int)> _stringMap;
    //private string _string;
    
    private StringThing(Dictionary<int, (int, int, int)> stringMap)
    {
        _stringMap = stringMap;
        //_string = str;
    }

    public override ExpressionSyntax VisitIdentifierName(IdentifierNameSyntax node)
    {
        var match = Regex.Match(node.Name, @"STRING_INDEX_(\d+)");
        if (match.Success)
        {
            var index = match.Groups[1].Value;
            var x = _stringMap[int.Parse(index)];
            //ALL_STRINGS_PARAMETER
            
            return SyntaxFactory.FunctionCallExpression(SyntaxFactory.IdentifierName("GET_STRING"), 
                SyntaxFactory.ExpressionListFunctionArgument(SyntaxFactory.SeparatedList(
                    new List<ExpressionSyntax>()
                    {
                        SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(x.Item1+1)),
                        SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(x.Item2)),
                        SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(x.Item3))
                    }
                ))
                );

        }
        return node;
    }
    
    public static SyntaxNode Rewrite(SyntaxNode node, Dictionary<int, (int, int, int)> stringMap)
    {
        var collector = new StringThing(stringMap);
        var newNode = collector.Visit(node);
        return newNode;
    }
}


/// <summary>
/// Wraps the generated script body into the entry expression.
///
/// The shape follows the carrier-table entry used by Luraph (see the public
/// <c>terrorlua/obfuscator-samples</c> collection): one single top level expression
///
/// <code>
/// return setmetatable((function(p1, p2, ..., ...) BODY end)(a1, a2, ...), {
///     __metatable = '&lt;sentinel&gt;',
///     __index = function(c, k) return c.F end,
///     __call = function(c, ...) return c.F()(...) end,
///     ...
/// }):F()()
/// </code>
///
/// so the first tokens of the output are <c>return setmetatable</c> and nothing friendly
/// (<c>local x = ...</c> preamble, comments, helper names) is visible at the top level: the whole
/// bootstrap, anti-tamper prologue and VM live inside the closure scope. The carrier adds
/// metatable traps (locked <c>__metatable</c>, silent <c>__newindex</c>, decoy <c>__index</c>).
/// </summary>
public class ScriptWrapper(Dictionary<NamedParameterSyntax, ExpressionSyntax> wrappedParameters)
    : LuaSyntaxRewriter
{
    /// <summary>Name of the carrier field that returns the VM entry (randomised per build).</summary>
    public string EntryField { get; init; } = "F";

    /// <summary>Value of the carrier's locked <c>__metatable</c>.</summary>
    public string MetatableSentinel { get; init; } = "locked";

    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    private static byte[] XorStr(int key, byte[] bytes)
    {
        var newBytes =  new byte[bytes.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            newBytes[i] = (byte)(bytes[i] ^ key);
        }

        //var strr = LuaEncoding.GetString(newBytes);
        return newBytes;
    }
    
    public override SyntaxNode VisitCompilationUnit(CompilationUnitSyntax node)
    {
        SyntaxNode newNode = base.VisitCompilationUnit(node) ?? throw new InvalidOperationException();
        
        var keys = wrappedParameters.Keys.ToList();
        keys.ShuffleList();

        var parameters = new List<ParameterSyntax>();
        var arguments = new List<ExpressionSyntax>();

        foreach (var parameter in keys)
        {
            parameters.Add(parameter);
            arguments.Add(wrappedParameters[parameter]);
        }
        
        // Wrap Strings inside shit

        if (FeatureFlag.IsEnabled(Feature.XOR_AND_WRAP_STRINGS))
        {
            var (literalStrings, rewrittenNode) = LiteralStringCollector.Collect(node);

            var allBytes = new List<byte>();
            var stringMap = new Dictionary<int, (int, int, int)>();
            
            
            // Can make the "encryption" better. A harder exec flow
            /* Ordered by the index the collector assigned (first appearance), never by dictionary
               iteration: a Dictionary<string, …> enumerates in hash-bucket order, and .NET randomises
               the string hash per process, so the same IB3_SEED produced a different byte layout (and
               a different, occasionally broken, build) on every run. */
            foreach (var literal in literalStrings.OrderBy(pair => pair.Value))
            {
                var prvXorKey = Ib3Random.GetInt32(1, 254);
                var prvXorBytes = XorStr(prvXorKey, LuaEncoding.GetBytes(literal.Key));
                stringMap[literal.Value] = (allBytes.Count, prvXorBytes.Length - 1, prvXorKey);
                
                allBytes.AddRange(prvXorBytes);
            }

            var encrypted = new List<TableFieldSyntax>();
            for (var i = 0; i < allBytes.Count; i++)
            {
                encrypted.Add(SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(allBytes[i]))));
            }
            
            parameters.Add(SyntaxFactory.NamedParameter($"ALL_STRINGS_PARAMETER"));
            
            
            arguments.Add(SyntaxFactory.TableConstructorExpression(SyntaxFactory.SeparatedList(encrypted)));

            newNode = StringThing.Rewrite(rewrittenNode, stringMap);
        }


        if (FeatureFlag.IsEnabled(Feature.PUSH_NUMBERS_INSIDE_VARARG))
        {
            var (literalNumbers, rewrittenNode1) = LiteralNumberRewriter.Collect(newNode);
            arguments.AddRange(literalNumbers.Select(t =>
                SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(t))));
            
            newNode = rewrittenNode1;

            /* Pack the numbers the wrapper was called with into one local table. Declaring it here,
               inside the wrapper body, keeps every `__IB_NUMS[i]` reference valid in nested functions
               that the AST rewriters create later. */
            var numbersDeclaration = SyntaxFactory.ParseStatement($"local {LiteralNumberRewriter.NumbersTableName} = {{...}}");
            var root = (CompilationUnitSyntax)newNode;
            var statementList = root.Statements;
            newNode = root.Update(statementList.Update(statementList.Statements.Insert(0, numbersDeclaration)), root.EndOfFileToken);
        }


        // TODO : Actually make this good. Laid a good foundation, I guess, before Im going absofuckinglutely crazy
        var x = (CompilationUnitSyntax)LuaSyntaxTree.ParseText(@"
local function GET_STRING(x, y, z)
    local s = """"
    for i = x, x+y do
        local a = ALL_STRINGS_PARAMETER[i]
        local b = z
  
        local r,p=0,1
        while a>0 or b>0 do
            if a%2~=b%2 then r=r+p end
            a,b,p=math_floor(a/2),math_floor(b/2),p*2
        end

        s = s .. string_char(r)
    end

    return s
end
", new LuaParseOptions(LuaSyntaxOptions.Luau)).GetRoot();
        
        var body = ((CompilationUnitSyntax)newNode).Statements;
        body = body.Update(body.Statements.InsertRange(0, x.Statements.Statements));

        var parameterText = string.Join(", ", parameters.Select(p => p.ToString()));
        if (parameterText.Length > 0) parameterText += ", ";
        parameterText += "...";

        var argumentText = BuildArguments(arguments);
        var bodyText = body.NormalizeWhitespace().ToFullString();
        var field = EntryField;
        var sentinel = MetatableSentinel;

        /* One expression, Luraph style: carrier table literal + locked metatable, entry invoked as a
           method of the carrier so no bare `(function() end)()` shape remains at the top level. */
        var shell = $"return setmetatable((function({parameterText}){bodyText} end)({argumentText}),"
                  + $"{{__metatable='{sentinel}',"
                  + $"__index=function(c,k)return c.{field} end,"
                  + $"__call=function(c,...)return c.{field}()(...) end,"
                  + $"__tostring=function(c)return '{sentinel}' end,"
                  + $"__len=function(c)return 0 end,"
                  + $"__newindex=function(c,k,v)end}}):{field}()()";

        return LuaSyntaxTree.ParseText(shell, new LuaParseOptions(LuaSyntaxOptions.Luau)).GetRoot();
    }

    private static readonly Regex HostNamePattern = new(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*$", RegexOptions.Compiled);

    /// <summary>
    /// Builds the call site argument list for the entry closure.
    ///
    /// The host functions the bootstrap runs on used to be handed over as plain text
    /// (<c>getfenv, math.cos, string.char, print, coroutine.yield, bit32 or bit, ...</c>), which told a
    /// reader exactly which library functions the VM relies on and where to hook it. Every argument
    /// that resolves to a global (a dotted name, or a <c>A or B</c> pair of them) is now fetched at run
    /// time through <c>_G</c>/<c>getfenv</c> from a byte-escaped name, so the tail only carries numbers
    /// and escape sequences. An inline resolver is emitted only when at least one argument needed it.
    /// </summary>
    private static string BuildArguments(List<ExpressionSyntax> arguments)
    {
        var hidden = 0;
        var rendered = new List<string>(arguments.Count);

        foreach (var argument in arguments)
        {
            var text = argument.ToFullString().Trim();
            var replacement = HideHostName(text);

            if (replacement is not null)
                hidden++;

            rendered.Add(replacement ?? text);
        }

        if (hidden == 0)
            return string.Join(", ", rendered);

        return $@"(function()
  local E = getfenv and getfenv() or _G
  local function Q(s)
    local v, i = E, 1
    while true do
      local d = s:find('.', i, true)
      local k = s:sub(i, d and d - 1)
      v = v and v[k]
      if not d then break end
      i = d + 1
    end
    return v
  end
  return {string.Join(", ", rendered)}
end)()";
    }

    private static string? HideHostName(string text)
    {
        if (HostNamePattern.IsMatch(text))
            return $"Q({StringLiteralEscaper.Escape(text)})";

        var index = text.IndexOf(" or ", StringComparison.Ordinal);
        if (index <= 0)
            return null;

        var left = text[..index].Trim();
        var right = text[(index + 4)..].Trim();

        if (!HostNamePattern.IsMatch(left))
            return null;

        var leftRendered = $"Q({StringLiteralEscaper.Escape(left)})";

        return HostNamePattern.IsMatch(right)
            ? leftRendered + " or " + $"Q({StringLiteralEscaper.Escape(right)})"
            : leftRendered + " or " + right;
    }

    /// <summary>
    /// Inserts statements at the start of the entry closure body — the statement list that holds the
    /// carrier return. A local declared there encloses everything the body later defines (including
    /// wrapClosure and its dispatcher), which is what makes a probe function usable as an upvalue from
    /// inside the dispatch loop.
    /// </summary>
    public static CompilationUnitSyntax InsertAtEntryBodyStart(CompilationUnitSyntax unit, IEnumerable<StatementSyntax> statements, string entryField)
    {
        foreach (var returnStatement in unit.DescendantNodes().OfType<ReturnStatementSyntax>())
        {
            if (returnStatement.Expressions.Count != 1 ||
                returnStatement.Expressions[0] is not TableConstructorExpressionSyntax table)
                continue;

            if (!table.Fields.Any(f => f is IdentifierKeyedTableFieldSyntax named && named.Identifier.Text == entryField))
                continue;

            if (returnStatement.Parent is not StatementListSyntax list)
                continue;

            var updated = list.Update(list.Statements.InsertRange(0, statements));
            return unit.ReplaceNode(list, updated);
        }

        throw new InvalidOperationException("carrier return statement not found");
    }

    /// <summary>
    /// Merges the anti-tamper prologue into the entry body, immediately before the statement that
    /// builds the carrier table. This runs after every AST rewriter, so the prologue is shipped
    /// verbatim (an earlier version inserted it before the rewriters, which turned the poison flag
    /// into a function parameter and reset it to 0).
    /// </summary>
    public static CompilationUnitSyntax InsertBeforeEntryReturn(CompilationUnitSyntax unit, IEnumerable<StatementSyntax> statements, string entryField)
    {
        foreach (var returnStatement in unit.DescendantNodes().OfType<ReturnStatementSyntax>())
        {
            if (returnStatement.Expressions.Count != 1 ||
                returnStatement.Expressions[0] is not TableConstructorExpressionSyntax table)
                continue;

            var isCarrier = table.Fields.Any(f => f is IdentifierKeyedTableFieldSyntax named && named.Identifier.Text == entryField);
            if (!isCarrier)
                continue;

            if (returnStatement.Parent is not StatementListSyntax list)
                continue;

            var index = list.Statements.IndexOf(returnStatement);
            var updated = list.Update(list.Statements.InsertRange(index, statements));
            return unit.ReplaceNode(list, updated);
        }

        throw new InvalidOperationException("carrier return statement not found");
    }

}