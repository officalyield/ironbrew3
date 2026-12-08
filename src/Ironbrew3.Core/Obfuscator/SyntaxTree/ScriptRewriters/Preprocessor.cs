// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Text;
using System.Text.RegularExpressions;

using System.Security.Cryptography;

using Ironbrew3.Core.Obfuscator.SyntaxTree.ScriptRewriters;
using Loretta.CodeAnalysis;
using Loretta.CodeAnalysis.Lua;
using Loretta.CodeAnalysis.Lua.Syntax;

namespace Ironbrew3.Core.Obfuscator.SyntaxTree;

public sealed partial class Preprocessor : LuaSyntaxRewriter
{
    private static readonly Encoding LuaEncoding = Encoding.GetEncoding(28591);
    
    // ReSharper disable once InconsistentNaming
    private static readonly Preprocessor _Preprocessor = new();
    private static bool _addPrivateEncryptionTable = false;
    private static bool _addPrivateScaleNumber = false;

    public static StatementListSyntax Process(SyntaxNode node)
    {
        MacroSystem.Reset();

        var processedNode = ((CompilationUnitSyntax)_Preprocessor.Visit(node));
        
        List<CompilationUnitSyntax> additions = [];

        if (MacroSystem.MarkersUsed)
        {
            additions.Add((CompilationUnitSyntax)LuaSyntaxTree.ParseText(MacroSystem.Prelude + "\n",
                new LuaParseOptions(LuaSyntaxOptions.Luau)).GetRoot());
        }
        
        if (_addPrivateEncryptionTable)
        {
            additions.Add((CompilationUnitSyntax)LuaSyntaxTree.ParseText(@"
local __PRIVATE__IB__CHARACTER_SET__ = {};
for i = 0,255 do __PRIVATE__IB__CHARACTER_SET__[i] = string.char(i); end;
", new LuaParseOptions(LuaSyntaxOptions.Luau)).GetRoot());
        }
        
        if (_addPrivateScaleNumber)
        {
            additions.Add((CompilationUnitSyntax)LuaSyntaxTree.ParseText(@"
local __PRIVATE__IB__SCALE__ = 100000000;
", new LuaParseOptions(LuaSyntaxOptions.Luau)).GetRoot());
        }

        return processedNode.Statements.Update(processedNode.Statements.Statements.InsertRange(0, additions.SelectMany(x => x.Statements.Statements)));
    }


    private static partial class Cryptography
    {
        /* Ciphers */
        public static string Rot13(string input) => RotRegex().Replace(input, c => ((char)(c.Value[0] + (char.ToLower(c.Value[0]) >= 'n' ? -13 : 13))).ToString());

        /* Encodings */
        public static string Base64Encode(string s) => Convert.ToBase64String(Encoding.ASCII.GetBytes(s));

        /* Hashes */
        public static string ComputeMd5Hash(string message)
        {
            using var md5 = MD5.Create();

            var input = Encoding.ASCII.GetBytes(message);
            var hash = md5.ComputeHash(input);

            var sb = new StringBuilder();
            foreach (var t in hash)
            {
                sb.Append(t.ToString("X2"));
            }

            return sb.ToString();
        }

        public static string ComputeSha1Hash(string message)
        {
            using var sha1 = SHA1.Create();

            var input = Encoding.ASCII.GetBytes(message);
            var hash = sha1.ComputeHash(input);

            var sb = new StringBuilder();
            foreach (var t in hash)
            {
                sb.Append(t.ToString("X2"));
            }

            return sb.ToString();
        }

        public static string ComputeSha384Hash(string message)
        {
            using var sha384 = SHA384.Create();

            var input = Encoding.ASCII.GetBytes(message);
            var hash = sha384.ComputeHash(input);

            var sb = new StringBuilder();
            foreach (var t in hash)
            {
                sb.Append(t.ToString("X2"));
            }

            return sb.ToString();
        }

        public static string ComputeSha256Hash(string message)
        {
            using var sha256 = SHA256.Create();

            var input = Encoding.ASCII.GetBytes(message);
            var hash = sha256.ComputeHash(input);

            var sb = new StringBuilder();
            foreach (var t in hash)
            {
                sb.Append(t.ToString("X2"));
            }

            return sb.ToString();
        }

        public static string ComputeSha512Hash(string message)
        {
            using var sha512 = SHA512.Create();

            var input = Encoding.ASCII.GetBytes(message);
            var hash = sha512.ComputeHash(input);

            var sb = new StringBuilder();
            foreach (var t in hash)
            {
                sb.Append(t.ToString("X2"));
            }

            return sb.ToString();
        }
        
        public static TableConstructorExpressionSyntax ComputeStringEncryption(string data, int key, int key2, int key3, int key4, int key5, int key6, int key7, int key8)
        {
            var rollingKey = key;

            var encrypted = new List<TableFieldSyntax>();
            foreach (var character in LuaEncoding.GetBytes(data))
            {
                rollingKey += key2;
                rollingKey -= key3;

                if (rollingKey > 0)
                    rollingKey -= key4;

                if (rollingKey < 0)
                    rollingKey += key5;

                
                switch (rollingKey)
                {
                    case < -1000:
                        rollingKey += key6;
                        break;
                    case > 2000:
                        rollingKey -= key7;
                        break;
                }

                if (rollingKey == 0)
                {
                    key2 += key8;
                    key3 += key8;
                    key4 += key8;
                    key5 += key8;
                    key6 += key8;
                    key7 += key8;
                    key8 += key8;
                }
                
                encrypted.Add(SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(character + rollingKey))));
            }

            return SyntaxFactory.TableConstructorExpression(SyntaxFactory.SeparatedList(encrypted));
        }

        [GeneratedRegex("[a-zA-Z]")]
        private static partial Regex RotRegex();
    }
    
    private static ExpressionSyntax GetInnerExpression(ExpressionSyntax node)
    {
        do
        {
            if (node is ParenthesizedExpressionSyntax parenthesis)
                node = parenthesis.Expression;
        } while (node is ParenthesizedExpressionSyntax);

        return node;
    }
    
    private static string GetString(string macro, FunctionCallExpressionSyntax node)
    {
        return node.Argument switch
        {
            StringFunctionArgumentSyntax stringFunctionArgument =>
                (string)stringFunctionArgument.Expression.Token.Value!,
            ExpressionListFunctionArgumentSyntax { Expressions.Count: 1 } exprList
                when GetInnerExpression(exprList.Expressions[0]) is LiteralExpressionSyntax { Token.Value: string toHash } => toHash,
            _ => throw new Exception($"Improper use of {macro}")
        };
    }

    private static FunctionCallExpressionSyntax EncryptString(string data)
    {
        _addPrivateEncryptionTable = true;
        var key = RandomNumberGenerator.GetInt32(500, 1000);
        var key2 = RandomNumberGenerator.GetInt32(50, 250);
        var key3 = RandomNumberGenerator.GetInt32(50, 250);
        var key4 = RandomNumberGenerator.GetInt32(50, 250);
        var key5 = RandomNumberGenerator.GetInt32(50, 250);
        var key6 = RandomNumberGenerator.GetInt32(1000, 2000);
        var key7 = RandomNumberGenerator.GetInt32(1000, 2000);
        var key8 = RandomNumberGenerator.GetInt32(-25, 25);
        
        var decryption = $@"
(function(__PRIVATE__IB__ENCRYPTED_TABLE__)
    local __PRIVATE__IB__ROLLING_KEY__ = {key}
    local __PRIVATE__IB__ROLLER_KEY__ = {key2}
    local __PRIVATE__IB__UNROLLER_KEY__ = {key3}
    local __PRIVATE__IB__PSHIFT_KEY__ = {key4}
    local __PRIVATE__IB__NSHIFT_KEY__ = {key5}
    local __PRIVATE__IB__TNRELOC_KEY__ = {key6}
    local __PRIVATE__IB__TPRELOC_KEY__ = {key7}
    local __PRIVATE__IB__PHANTOM_KEY = {key8}

    local __PRIVATE__IB__DECRYPTED_STRING__ = ''

    for i = 1, #__PRIVATE__IB__ENCRYPTED_TABLE__ do 
        
        __PRIVATE__IB__ROLLING_KEY__ += __PRIVATE__IB__ROLLER_KEY__
        __PRIVATE__IB__ROLLING_KEY__ -= __PRIVATE__IB__UNROLLER_KEY__

        if __PRIVATE__IB__ROLLING_KEY__ > 0 then 
            __PRIVATE__IB__ROLLING_KEY__ -= __PRIVATE__IB__PSHIFT_KEY__
        end

        if __PRIVATE__IB__ROLLING_KEY__ < 0 then 
            __PRIVATE__IB__ROLLING_KEY__ += __PRIVATE__IB__NSHIFT_KEY__
        end

        if __PRIVATE__IB__ROLLING_KEY__ < -1000 then 
            __PRIVATE__IB__ROLLING_KEY__ += __PRIVATE__IB__TNRELOC_KEY__
        elseif __PRIVATE__IB__ROLLING_KEY__ > 2000 then 
            __PRIVATE__IB__ROLLING_KEY__ -= __PRIVATE__IB__TPRELOC_KEY__
        end

        if __PRIVATE__IB__ROLLING_KEY__ == 0 then 
            __PRIVATE__IB__ROLLER_KEY__ += __PRIVATE__IB__PHANTOM_KEY
            __PRIVATE__IB__UNROLLER_KEY__ += __PRIVATE__IB__PHANTOM_KEY
            __PRIVATE__IB__PSHIFT_KEY__ += __PRIVATE__IB__PHANTOM_KEY
            __PRIVATE__IB__NSHIFT_KEY__ += __PRIVATE__IB__PHANTOM_KEY
            __PRIVATE__IB__TNRELOC_KEY__ += __PRIVATE__IB__PHANTOM_KEY
            __PRIVATE__IB__TPRELOC_KEY__ += __PRIVATE__IB__PHANTOM_KEY
            __PRIVATE__IB__PHANTOM_KEY += __PRIVATE__IB__PHANTOM_KEY
        end


        __PRIVATE__IB__DECRYPTED_STRING__ = __PRIVATE__IB__DECRYPTED_STRING__ .. __PRIVATE__IB__CHARACTER_SET__[__PRIVATE__IB__ENCRYPTED_TABLE__[i]-__PRIVATE__IB__ROLLING_KEY__]
    end

    return __PRIVATE__IB__DECRYPTED_STRING__
end)
            ";

        var parsed = (PrefixExpressionSyntax) SyntaxFactory.ParseExpression(decryption);

        var result = SyntaxFactory.FunctionCallExpression(parsed, SyntaxFactory.TableConstructorFunctionArgument(Cryptography.ComputeStringEncryption(data, key, key2, key3, key4, key5, key6, key7, key8)));
        return result;
    }
    
    private static double EncryptNumberSBox(double number, byte[] sbox, int key, int sBoxKey)
    {
        _addPrivateScaleNumber = true;
        var scale = 100000000;
        var bigNum = Math.Floor(number * scale + 0.5);
        var L = Math.Floor(bigNum / scale);
        var R = bigNum % scale;
        
        for (var i = 1; i <= 16; i++)
        {
            var sVal = sbox[(int)(R % 128)];
            var f = (sVal * (key + i) + (i * 98765)) % scale;
            var temp = R;
            R = (L + f) % scale;
            L = temp;
        }
        return Math.Floor(L * scale + R);
    
    }
    
    private static FunctionCallExpressionSyntax EncryptNumber(double data)
    {
        
        // if the data with decimal number is bigger than 9999999.9999999, we cant encrypt it properly
        // if the integer number is bigger than 99999999, we cant encrypt it properly
        if ((data != Math.Floor(data) && Math.Abs(data) > 9999999.9999999) || (data == Math.Floor(data) && Math.Abs(data) > 99999999))
        {
            throw new Exception("Number too big to encrypt with IB_ENC_NUM");
        }

        // data to double
        var number = data;
        var numKey = RandomNumberGenerator.GetInt32(1000, 5000);
        // generate 256 byte s-box
        var sBox = new byte[256];
        var sBoxKey = 255;
        using (var rng = RandomNumberGenerator.Create())
        {
            rng.GetBytes(sBox);
        }
        var encryptedNumber = EncryptNumberSBox(number, sBox, numKey, sBoxKey);
        
        // sbox table in lua string
        string sBoxFields = "{";
        for (var i = 0; i < sBox.Length; i++)
        {
            sBoxFields += $"{sBox[i]+sBoxKey}, ";
        }
        // remove last comma and space
        sBoxFields = sBoxFields[..^2];
        sBoxFields += "};";

        var isInteger = number == Math.Floor(number) ? true : false;
        
        var encryption = $@"
(function()
    local S = {sBoxFields}
    local scale = __PRIVATE__IB__SCALE__
    local big_num = math.floor({encryptedNumber} + 0.5)
            

    local L = math.floor(big_num / scale)
    local R = big_num % scale
    for i = 16, 1, -1 do
        local s_val = S[(math.floor(L % 128)) + 1] - {sBoxKey}
        local f = (s_val * ( {numKey} + i) + (i * 98765)) % scale

        local temp = L
        L = (R - f) % scale
        if L < 0 then L = L + scale end
        R = temp
    end

    local final = (L * scale + R) / scale

            ";

        if (isInteger)
        {
            encryption += "return math.floor(final)\n";
        } else
        {
            encryption += "return final\n";
        }
        
        encryption += "end)";
        
        
        // generate random string using the alfabet for funny
        var encryptionKey = new char[64];
        const string alfabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+";
        for (var i = 0; i < encryptionKey.Length; i++)
        {
            encryptionKey[i] = alfabet[RandomNumberGenerator.GetInt32(0, alfabet.Length)];
        }
        var encryptionKeyString = new string(encryptionKey);
        
        var encrypted = new List<TableFieldSyntax>
        {
            SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(RandomNumberGenerator.GetInt32(0, 255)))),
            SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(RandomNumberGenerator.GetInt32(0, 255)))),
            SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(RandomNumberGenerator.GetInt32(0, 255)))),
            SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.NumericalLiteralExpression, SyntaxFactory.Literal(RandomNumberGenerator.GetInt32(0, 255)))),
            SyntaxFactory.UnkeyedTableField(SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression, SyntaxFactory.Literal(Cryptography.Base64Encode(Convert.ToBase64String(Encoding.ASCII.GetBytes(encryptionKeyString)))))),
        };
        var parsed = (PrefixExpressionSyntax) SyntaxFactory.ParseExpression(encryption);
        var result = SyntaxFactory.FunctionCallExpression(parsed, SyntaxFactory.TableConstructorFunctionArgument(SyntaxFactory.TableConstructorExpression(SyntaxFactory.SeparatedList(encrypted))));
        
        return result;

    }
    
    private static double GetNumber(string macro, FunctionCallExpressionSyntax node)
    {
        if (node.Argument is ExpressionListFunctionArgumentSyntax { Expressions.Count: 1 } eeee)
        {
            var inner = GetInnerExpression(eeee.Expressions[0]);

            return inner switch
            {
                LiteralExpressionSyntax { Token.Value: double a } => a,
                UnaryExpressionSyntax { Operand: LiteralExpressionSyntax { Token.Value: double b } } => b,
                _ => throw new Exception("improper use of " + macro)
            };
        }
        
        throw new Exception("improper use of " + macro);
    }
    
    /// <summary>
    /// Protection macros (§ MacroSystem) expand before anything else touches the tree.
    /// <c>IB_NO_VIRTUALIZE</c>, <c>IB_HOT_LOOP</c>, <c>IB_FAST_CALL</c>, <c>IB_NO_FLATTEN</c> and
    /// <c>IB_PROTECT_MORE</c> all take a single function expression.
    /// </summary>
    private static SyntaxNode? TryExpandMacro(FunctionCallExpressionSyntax node, string name)
    {
        if (!MacroSystem.TryGetMarker(name, out var marker))
            return null;

        return MacroSystem.Expand(name, marker, node);
    }

    public override SyntaxNode VisitFunctionCallExpression(FunctionCallExpressionSyntax node)
    {
        if (node.Expression is not IdentifierNameSyntax ident)
            return base.VisitFunctionCallExpression(node)!;

        if (TryExpandMacro(node, ident.Name) is { } macro)
            return macro;

        return (ident.Name switch
        {
            /* Crashing */
            "IB_CRASH" => SyntaxFactory.ParseExpression($@"
__PRIVATE__IB__SETMETATABLE__('__PRIVATE__IB__REQUEST_STACK__', (function()
__PRIVATE__IB__CRASH_PREVENTION__ = nil
local __PRIVATE__IB__ENVIRONMENT__ = '__PRIVATE__IB__REQUEST_ENVIRONMENT__'
__PRIVATE__IB__ENVIRONMENT__['math'] = nil
__PRIVATE__IB__ENVIRONMENT__['os'] = nil
__PRIVATE__IB__ENVIRONMENT__['io'] = nil
__PRIVATE__IB__ENVIRONMENT__['string'] = nil
__PRIVATE__IB__ENVIRONMENT__['debug'] = nil
__PRIVATE__IB__ENVIRONMENT__['game'] = nil
__PRIVATE__IB__ENVIRONMENT__['getfenv'] = nil
__PRIVATE__IB__ENVIRONMENT__['error'] = nil
__PRIVATE__IB__ENVIRONMENT__['syn'] = nil
__PRIVATE__IB__ENVIRONMENT__['getrawmetatable'] = nil
__PRIVATE__IB__ENVIRONMENT__['getmetatable'] = nil
while print do 
    print('stop analyzing my software now pls. i will sue you if u keep going.\t\t\t\t\t\t\t\t\t\t\7\t\t\t\t\t\t\t\t\t\t\7\t\t\t\t\t\t\t\t\t\t\7\t\t\tstop analyzing my software now pls. i will sue you if u keep going. - memcorrupt\t\t\t\t\t\t\t\7\t\t\t\t\t\t\t\t\t\t\7\t\t\t\t\t\t\t\t\t\tstop analyzing my software now pls. i will sue you if u keep going. - memcorrupt\7\t\t\t\t\t\t\t\t\t\t\7')
end
while true do end
while {RandomNumberGenerator.GetInt32(1, 10)} do end
while true do end
return {{
		__index = function() 
            while true do end
            while {RandomNumberGenerator.GetInt32(1, 10)} do end
            while true do end
            return __PRIVATE__IB__VARARG_EXPR_WRAPPER__ 
        end,
		__newindex = function(__PRIVATE__IB__PASSED_STACK__, __PRIVATE__IB__PASSED_INDEX__)
            while true do end
            while {RandomNumberGenerator.GetInt32(1, 10)} do end
            while true do end
            __PRIVATE__IB__RAWSET__(__PRIVATE__IB__PASSED_STACK__, __PRIVATE__IB__PASSED_INDEX__, __PRIVATE__IB__VARARG_EXPR_WRAPPER__)
        end
}}
end)(), (function()
    local __PRIVATE__IB__STR_REQUEST__ = '{Cryptography.ComputeSha512Hash("__IB__PRIVATE_FUNNY_STRING__{RandomNumberGenerator.GetInt32(1, 500000)}__")}'
    local __PRIVATE__IB__UPVALUES__ = '__PRIVATE__IB__REQUEST_UPVALUES__'
    
    for i = 1, #__PRIVATE__IB__UPVALUES__ do 
        __PRIVATE__IB__UPVALUES__[i] = {{}}
    end

    for __PRIVATE__IB__TARGET_ENV__ = 0, 5 do 
        __PRIVATE__IB__SETFENV__(__PRIVATE__IB__TARGET_ENV__, {{}})
    end
    
    while true do end
    while {RandomNumberGenerator.GetInt32(1, 10)} do end
    while true do end
end)())
            "),
            "IB_INTEGRITYCHECK" => SyntaxFactory.FunctionCallExpression(SyntaxFactory.IdentifierName("__PRIVATE__IB__CRASH_PREVENTION__"), node.Argument),
            
            /* Security */
            "IB_ENCRYPT" => EncryptString(GetString(ident.Name, node)),
            
            "IB_ENC_NUM" => EncryptNumber(GetNumber(ident.Name, node)),

            /* 
            /* Ciphers */
            "IB_CIPHER_ROT13" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.Rot13(GetString(ident.Name, node)))),
            /* Encodings */
            "IB_ENCODING_BASE64" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.Base64Encode(GetString(ident.Name, node)))),
            /* Hashes */
            "IB_HASH_MD5" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.ComputeMd5Hash(GetString(ident.Name, node)))),
            "IB_HASH_SHA1" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.ComputeSha1Hash(GetString(ident.Name, node)))),
            "IB_HASH_SHA256" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.ComputeSha256Hash(GetString(ident.Name, node)))),
            "IB_HASH_SHA384" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.ComputeSha384Hash(GetString(ident.Name, node)))),
            "IB_HASH_SHA512" => SyntaxFactory.LiteralExpression(SyntaxKind.StringLiteralExpression,
                SyntaxFactory.Literal(Cryptography.ComputeSha512Hash(GetString(ident.Name, node)))),
            _ => base.VisitFunctionCallExpression(node)
        })!;
    }
}