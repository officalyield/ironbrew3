// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
 namespace Ironbrew3.Core.Obfuscator.Builders.Free.Building;

 internal static class ScriptParts
 {
	 public const string ObfuscatorName = "Ironbrew";
	 
	 // Yes I am 100% aware there is a "cleaner" method to do this, but this is the fastest method for me to implement. Suck a cock.
	 // none of these starting locals requires eachother, order will be randomized
	 public static readonly Dictionary<string, string> Pri1TopPart = new()
	 {
		 {"typeof", "type"},
		 {"table_concat", "table.concat"},
		 
		 {"mgetfenv", "getfenv"},
		 {"m_ENV", "_ENV"},
		 
		 {"to_string", "tostring" },
		 {"string_sub", "string.sub" },
		 {"string_char", "string.char"},
		 {"string_byte", "string.byte"},
		 {"string_len", "string.len" },
		 
		 {"to_number", "tonumber"},
		 {"math_pi", "math.pi"},
		 {"math_floor", "math.floor"},
		 {"math_sin", "math.sin" },
		 {"math_cos", "math.cos" },
		 {"math_log", "math.log" },
		 {"math_abs", "math.abs" },
		 {"math_min", "math.min" },
		 {"math_max", "math.max" },
		 {"math_sqrt", "math.sqrt" },
		 {"math_ceil", "math.ceil" },
		 {"math_deg", "math.deg" },
		 {"math_rad", "math.rad" },
		 {"math_atan2", "math.atan2"},
		 {"math_pow", "math.pow"},
		 {"math_exp", "math.exp"},
		 {"math_fmod", "math.fmod"},
		 {"coro_create", "coroutine.create"},
		 {"string_unpack", "string.unpack"},
		 {"count", "select"},
		 {"string_gsub", "string.gsub"},
		 {"string_format", "string.format"},
		 {"coro_yield", "coroutine.yield"},
		 {"mpairs", "pairs"},
		 {"mipairs", "ipairs"},
		 {"exception", "error"},
		 {"table_unpack", "table.unpack or unpack"},
		 {"coro_resume", "coroutine.resume"},
		 {"protected_call", "pcall"},
		 {"bit_lib", "bit32 or bit"},
		 {"output", "print"},
		 {"ttisnumber", "function(v) return type(v) == 'number' end"},
		 {"ttisfunction", "function(v) return type(v) == 'function' end"},
		 
		 {"_IB_CONDITION_RESULT_", "print"},
		 
		 {"_IB_EMPTY_STRING_", "''"},
		 {"_IB_ALWAYS_EMPTY_STRING_", "''"},
		 {"_IB_ALWAYS_HASH_STRING_", "'#'"},
		 
		 
		 // Replaced with a function generating this
		 /*{"xor_tab", @"
{
	{0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, },
	{1, 0, 3, 2, 5, 4, 7, 6, 9, 8, 11, 10, 13, 12, 15, 14, },
	{2, 3, 0, 1, 6, 7, 4, 5, 10, 11, 8, 9, 14, 15, 12, 13, },
	{3, 2, 1, 0, 7, 6, 5, 4, 11, 10, 9, 8, 15, 14, 13, 12, },
	{4, 5, 6, 7, 0, 1, 2, 3, 12, 13, 14, 15, 8, 9, 10, 11, },
	{5, 4, 7, 6, 1, 0, 3, 2, 13, 12, 15, 14, 9, 8, 11, 10, },
	{6, 7, 4, 5, 2, 3, 0, 1, 14, 15, 12, 13, 10, 11, 8, 9, },
	{7, 6, 5, 4, 3, 2, 1, 0, 15, 14, 13, 12, 11, 10, 9, 8, },
	{8, 9, 10, 11, 12, 13, 14, 15, 0, 1, 2, 3, 4, 5, 6, 7, },
	{9, 8, 11, 10, 13, 12, 15, 14, 1, 0, 3, 2, 5, 4, 7, 6, },
	{10, 11, 8, 9, 14, 15, 12, 13, 2, 3, 0, 1, 6, 7, 4, 5, },
	{11, 10, 9, 8, 15, 14, 13, 12, 3, 2, 1, 0, 7, 6, 5, 4, },
	{12, 13, 14, 15, 8, 9, 10, 11, 4, 5, 6, 7, 0, 1, 2, 3, },
	{13, 12, 15, 14, 9, 8, 11, 10, 5, 4, 7, 6, 1, 0, 3, 2, },
	{14, 15, 12, 13, 10, 11, 8, 9, 6, 7, 4, 5, 2, 3, 0, 1, },
	{15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 0, },
}
"}*/
	 };
	 
	 public static readonly Dictionary<string, string> TopParts = new()
	 {

		 
		 {"table_move", @"
table.move or function(src, first, last, offset, dst)
	for i = 0, last - first do 
		dst[offset + i] = src[first + i] 
	end
end"},
		 {"table_create", @"
table.create or function(n, v)
	local t = {{}}
	for i = 1, n do			
		t[i] = v
	end
	return t
end
"},
	 };
	 
	 // requirement for localsPart2: requires some local from localsPart1
	 private static readonly List<string> LowerParts = new()
	 {
		 @"local bitwise_lshift, bitwise_rshift, bitwise_and = nil;",
		 @"local table_pack = table.pack or function(...) 
			return {n = count('#', ...), ...}
		end;",
		 @"local xor_tab = (function()
		local t = {}
		for r = 0, 15 do
			t[r] = {}
			for c = 0, 15 do
				local a, b, x, p = r, c, 0, 1
				while a > 0 or b > 0 do
					if a % 2 ~= b % 2 then
						x = x + p
					end
					a, b, p = math_floor(a / 2), math_floor(b / 2), p * 2
				end
				t[r][c] = x
			end
		end
		return t
	end)()",
	 };


	 public static readonly Dictionary<string, string> DebugParts = new()
	 {
		 {
			 "dump", @"nil; dump = function(o)
   if typeof(o) == 'table' then
      local s = '{ '
      for k,v in mpairs(o) do
         if typeof(k) ~= 'number' then k = '""'..k..'""' end
         s = s .. '['..k..'] = ' .. dump(v) .. ','
      end
      return s .. '} '
   else
      return to_string(o)
   end
end
"
		 },
	 };
	 

	 public static IEnumerable<string> ShuffleStrings(IEnumerable<string> items)
	 {
		 var newList = new List<string>(items);
		 newList.ShuffleList();
		 return newList;
	 }

	 public static string Start() => string.Join('\n', ShuffleStrings(LowerParts)) + '\n';


	 public const string VersionCheck = $@"
if string_char and coro_create and string_unpack and to_number and string_gsub and math_floor and
   coro_yield and mpairs and mipairs and exception and typeof and table_unpack and coro_resume and protected_call then 
else
-- Host is missing a primitive the VM needs. The reference builds printed a diagnostic here; that is a
-- free hint, so the check just falls through and the VM derails on its own (no message, no banner).
end
	";
	public const string CharacterSet = @"
local character_set = {}
for code = 0, 255 do 
	character_set[code] = string_char(code)
end
	";

	public const string BitwiseXor = @"
local bitwise_xor = bit_lib and bit_lib.bxor or function(a,b)
  a = a % (2^32)
  b = b % (2^32)
  local res, c = 0, 1
  while a > 0 and b > 0 do
    local a2, b2 = a % 16, b % 16 
    res = res + xor_tab[a2 + 1][b2 + 1] * c
    a = (a-a2) / 16
    b = (b-b2) / 16
    c = c * 16
  end
  res = res + a * c + b * c
  return res
end
";

	public const string BitwiseXorString = @"
local bitwise_xor_string = function(key, str)
	local s = ''
	for i = 1, #str do
		s = s .. string_char(bitwise_xor(key, string_byte(str, i)))
	end
	return s
end
";

    public const string BitwiseOr = @"
local bitwise_or = bit_lib and bit_lib.bor or function(a,b)
    return 2^32 - 1 - bitwise_and(2^32 - a, 2^32 - b)
end
";

    public const string BitwiseAnd = @"
bitwise_and = bit_lib and bit_lib.band or function(a,b)
	local p,c=1,0
	while a>0 and b>0 do
		local ra,rb=a%2,b%2
		if ra+rb>1 then 
			c=c+p 
		end
		a,b,p=(a-ra)/2,(b-rb)/2,p*2
	end
    return c
end    
";

    public const string BitwiseLeftShift = @"
bitwise_lshift = bit_lib and bit_lib.lshift or function(a, disp)
	if disp < 0 then 
		return bitwise_rshift(a, -disp) 
	end

	return (a * 2 ^ disp) % 2 ^ 32
end
";

    public const string BitwiseRightShift = @"
bitwise_rshift = bit_lib and bit_lib.rshift or function(a, disp)
	if disp < 0 then 
		return bitwise_lshift(a, -disp) 
	end
	
	return math_floor(a % 2 ^ 32 / 2 ^ disp)
end
";

    public const string RawImage = @"
local ib_image = BYTECODE_STRING;
";

    public const string Decoder = @"
local bytecode = string_gsub(ib_image, '..', function(d)
    return character_set[to_number(d, 16)]
end)
	";

    public const string Deserializer = @"
DECL0
DECL1
DECL2
local module = {
	MODULE0
	MODULE1
};
local function read_byte()
	local b = string_unpack('>B', bytecode, position);
	position = position + 1;
	return b;
end;
READER0
READER1
";

    public const string DeclarePosition = @"
local position = 1;
";
    
    public const string DeclareStrings = @"
local constants_table = {}
	";
    
    public const string DeclarePrototypes = @"
local prototype_list = {}
	";
    
    public const string ModuleStringList = @"
	[STRLIST_INDEX] = constants_table,
";

    public const string ModulePrototypeList = @" 
	[PROTOLIST_INDEX] = prototype_list,
";
    
    public const string ReadInteger = @"
local function read_integer()
	local int = string_unpack('i4', bytecode, position);
	position = position + 4;
	return int;
end;
";
    
    public const string ReadUnsignedInteger = @"
local function read_unsigned_integer()
	local result = 0;
	for i = 0, 7 do
		local value = read_byte();
		result = bitwise_or(result, bitwise_lshift(bitwise_and(value, 127), i * 7));
		if bitwise_and(value, 128) == 0 then
			break;
		end;
	end;
	return result;
end;
";

    // Module Deserializers

    /*
     * --[[if constantType == CONSTANTTYPE0 then
		CONSTANTBODY0
	elseif constantType == CONSTANTTYPE1 then
		CONSTANTBODY1
	elseif constantType == CONSTANTTYPE2 then
		CONSTANTBODY2
	elseif constantType == CONSTANTTYPE3 then
		CONSTANTBODY3
	elseif constantType == CONSTANTTYPE4 then
		CONSTANTBODY4
	elseif constantType == CONSTANTTYPE5 then
		CONSTANTBODY5 -- Todo add this
	end;
--]]

     */
    
    public const string ConstantDeserializer = @"
local constantCount = read_unsigned_integer()
for i = 1, constantCount do
	local constantType = read_byte();
	CONSTANTBINARYTREE
end;
	";

    public const string DeserializeNil = @"
constants_table[i] = nil
";
    
    public const string DeserializeBoolean = @"
constants_table[i] = read_byte() ~= 0;
";
    
    public const string DeserializeBooleanTrue = @"
constants_table[i] = true;
";
    
    public const string DeserializeBooleanFalse = @"
constants_table[i] = false;
";
    
    public const string DeserializeNumber = @"
local d = string_unpack('d', bytecode, position);
position = position + 8;
constants_table[i] = d;
";
    
    public const string DeserializeString = @"
local size = read_unsigned_integer()
local str = ''
if size ~= 0 then
	str = string_unpack('c' .. size, bytecode, position)
	position = position + size
end
constants_table[i] = str
";
    
    public const string PrototypeDeserializer = @"
local protoCount = read_unsigned_integer()
for i = 1, protoCount do
	local prototype = {
		[PROTOTYPEINDEX1] = {},
		[PROTOTYPEINDEX2] = {},
	}
	DeserializerInsert0
	DeserializerInsert1
	DeserializerInsert2
end
	";

    // Prototype Deserializers

    public const string InsertPrototype = @"
prototype_list[i] = prototype
	";
    
    public const string BasicInformation = @"
prototype[PARAMETERCOUNT_INDEX] = read_byte()
	";

    public const string Instructions = @"
local instructionsLength = read_unsigned_integer()
prototype[INSTRUCTIONSCOUNT_INDEX] = instructionsLength;
local instructionsTable = prototype[INSTRUCTIONS_INDEX]
for i = 1, instructionsLength do
	local aux = {}
	local instruction = {};

	REGISTERREAD0
	REGISTERREAD1
	REGISTERREAD2
	REGISTERREAD3
	REGISTERREAD4
	REGISTERREAD5
	REGISTERREAD6
	REGISTERREAD7
end;
	";
    
    public const string EnumRead = @"
instruction[INSTRUTIONENUM_INDEX] = read_integer();
	";
    public const string AuxRead = @"
for i = 1, read_byte() do 
	aux[i] = AUXDECODE
end
	";
    public const string ARegisterRead = @"
instruction[A_REGISTER] = read_integer();	
	";
    public const string BRegisterRead = @"
instruction[B_REGISTER] = read_integer();
	";    
    public const string CRegisterRead = @"
instruction[C_REGISTER] = read_integer();
	";    
    public const string DRegisterRead = @"
instruction[D_REGISTER] = read_integer()
	";
    public const string SetInstructionDeserializer = @"
instructionsTable[i] = instruction
	";
    public const string SetAuxDeserializer = @"
instruction[AUX_INDEX] = aux
	";
    
    // Interpreter
    public const string Wrapper = $@"
local function wrapClosure(module, proto, upvals)
  local function dispatch(stack, varargs)
	WRAPPERDECLARE0
	WRAPPERDECLARE1
	WRAPPERDECLARE2
	WRAPPERDECLARE3
	WRAPPERDECLARE4
	WRAPPERDECLARE5
	WRAPPERDECLARE6
	WRAPPERDECLARE7
    while true do
      INTEGRITY_HOOK
      POISON_HOOK
      local inst = instructions[pc];
      pc = pc + 1;

      REGISTER0
      REGISTER1
      REGISTER2
      REGISTER3
      REGISTER4
      REGISTER5
      TRACE_HOOK
	  BINARY_TREE
    end;
  end;
  local function wrapped(...)
    local passed = table_pack(...);

	local protoParamenerCount = proto[PARAMETERCOUNT_INDEX];

    local stack = {{}};
    local varargs = {{
      [VARARGLEN_INDEX] = 0,
      [VARARGLIST_INDEX] = {{}}
    }};
    table_move(passed, 1, protoParamenerCount, 0, stack);

	local varargs_len = passed.n - protoParamenerCount;


    if protoParamenerCount < passed.n then
      local start = protoParamenerCount + 1;
      local len = passed.n - protoParamenerCount;
      varargs[VARARGLEN_INDEX] = len;
      table_move(passed, protoParamenerCount + 1, passed.n, 1, varargs[VARARGLIST_INDEX]);
    end;
    local result = table_pack(protected_call(dispatch, stack, varargs));
    if result[1] then
      return table_unpack(result, 2, result.n);
    else
      POISON_GUARD
      exception(result[2], 0);
    end;
  end;
  return wrapped;
end;

WRAPPERENTRY
	";

    public const string DeclareTop = @"
local top = -1
";

    public const string DeclarePC = @"
local pc = 1
";

    public const string DeclareOpenUpvalues = @"
local open_upvalues = {}
";

    public const string DeclareGeneralizedIterators = @"
local generalized_iterators = {}
";

    public const string DeclareConstants = @"
local constants = module[STRLIST_INDEX];	
";

    public const string DeclareInstructions = @"
local instructions = proto[INSTRUCTIONS_INDEX];
";

    public const string DeclareEnv = @"
local env = mgetfenv and mgetfenv() or m_ENV
";

    public const string DeclareVState = @"
local vstate = 0
";

    public const string SetARegister = @"
local OP_A = inst[A_REGISTER]
	";
    
    public const string SetBRegister = @"
local OP_B = inst[B_REGISTER]
	";
    
    public const string SetCRegister = @"
local OP_C = inst[C_REGISTER]
	";
    
    public const string SetDRegister = @"
local OP_D = inst[D_REGISTER]
	";
    
    public const string SetEnum = @"
local enum = inst[INSTRUTIONENUM_INDEX]
	";
    
    public const string SetAux = @"
local auxValues = inst[AUX_INDEX]
	";

    // Don't include this in tests and beta
	public const string Watermark = $@"--[===========================================================================================================================[
VM IDENTIFIER: session
VERSION: {ObfuscatorName} 0.0.1


@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@.  @@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@...@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@#------*@@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@.  @@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@...@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@==========@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@.  @@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@...@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@===%@@%===@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@.  @@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@..:@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@===@@@@@@===@@@@@@@@@@@@@@@@@@@@
@@@@@@@@:..@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@:::@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@===@@@@@@===@@@@@@@@@@@@@@@@@@@@
@@@@@@@@:..@@@@@@@@+..:.@@@@@*@@@-@@@@@@@@@@@:...:@@@@@@:::@@::::@@@@@@@@@@%:::@@@@@%::::%@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@===@@@@@@@@@@@@@@@@@@@@
@@@@@@@@:..@@@@=@@=..@@..@@@@:   +@*@@@@-..%.......@@@@@::--::::::-@@@@*::*::::-@@@::::::::@@@@:::@@@@@%:::@@@@@:::@@@@@@@@@@@@===@@@@@@@@@@@@@@@@@@@@
@@@@@@@@:..@@@@=....@@@@@@@:       *@@@@-...........@@@@::-::::::::@@@@*:::::::@@@::::::::::@@@=::@@@@@::::@@@@@::=@@@@@@@@@@*===@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@:::@@@@=:::@@@@@@@          -%@@-...%@@@@...@@@@::::@@@@+:::@@@*:::@@@@@@:::@@@@@%:::@@@::-@@@@::::@@@@@::@@@@@@@@@=====@@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@-::@@@@=::=@@@@@#@%+:     :*@@-@=::-@@@@@#::@@@@---@@@@@@-::@@@*::-@@@@@@::#@@@@@@*::@@@:::@@@@::::-@@@-::@@@@@@@@%======@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@-::@@@@+::@@@@@@@@@@@@@@@@@@@@@@=::@@@@@@@::-@@@---@@@@@@@---@@*--%@@@@@---@@@@@@@@--=@@=--@@@+-=::-@@@::=@@@@@@@@%@@%====@@@@@@@@@@@@@@@@@@@@
@@@@@@@@-::@@@@+::@@@@@@@@@@@@@@@@@@@@@@=::@@@@@@@::-@@@--=@@@@@@@---@@*--@@@@@@--------------@@@--@@@--@*--@@@--@@@@@@@@@@@@@@++++@@@@@@@@@@@@@@@@@@@
@@@@@@@@-::@@@@+::@@@@@@#:@@@@# @@@@@ @@=::@@@@@@@::-@@@--#@@@@@@@---@@*--@@@@@@--------------@@@---@@--@@--@@+--@@@@@@@@@@@@@@@+++@@@@@@@@@@@@@@@@@@@
@@@@@@@@---@@@@+--@@@@@@% .@@*   @@@  @@=--@@@@@@@::=@@@--+@@@@@@@---@@#--@@@@@@---##########+@@@=--@@--@@--@@--=@@@@@@@@@@@@@@@+++@@@@@@@@@@@@@@@@@@@
@@@@@@@@=--@@@@+--@@@@@@@             @@=--@@@@@@@--=@@@===@@@@@@@--=@@#--@@@@@@---@@@@@@@@@@@@@@@--@=-=@@=--@--@@@@@@#+@@@@@@@@+++@@@@@@@@@@@@@@@@@@@
@@@@@@@@=--@@@@+--@@@@@@@   @    :@   %@+--@@@@@@@--=@@@===@@@@@@@==+@@#==@@@@@@===@@@@@@@@@@@@@@@==@==@@@%--#--@@@@@@+++@@@@@@@+++@@@@@@@@@@@@@@@@@@@
@@@@@@@@=--@@@@*--@@@@@@%#   @@@@@   @@@+--@@@@@@@--=@@@===@@@@@@===@@@#==@@@@@@@===@@@@@@+==+@@@@==+==@@@@=====@@@@@@+++@@@@@@+++%@@@@@@@@@@@@@@@@@@@
@@@@@@@@=--@@@@*--@@@@@@@@.         ##@@+--@@@@@@@--=@@@====+@@@====@@@#==@@@@@@@====@@@@+===@@@@@@====@@@@====@@@@@@@#+++*@@%++++@@@@@@@@@@@@@@@@@@@@
@@@@@@@@===@@@@*==@@@@@@@@@+       @%@@@+--@@@@@@@--+@@@==%========@@@@#==@@@@@@@@==========@@@@@@@===#@@@@+===@@@@@@@@*+++++++++@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@===@@@@*==@@@@@@@@@#@*   @@%@@@@+==@@@@@@@==+@@@==%#======@@@@@#==@@@@@@@@@========@@@@@@@@===@@@@@@==+@@@@@@@@@%++++++*@@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@@@@@@@@@@@@@@@@@@@@@@%@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@#*#@@@@@@@@@@@@@@@@@@@@@%**#@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@
@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@@
]===========================================================================================================================]
";
}