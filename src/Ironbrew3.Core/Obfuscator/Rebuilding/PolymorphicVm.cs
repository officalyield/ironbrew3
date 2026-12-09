// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using System.Text;
using Ironbrew3.Core.Obfuscator.Builders.Free.Building;
using Ironbrew3.Core.Obfuscator.Builders.Free.Opcodes;
using Ironbrew3.Core.Obfuscator.Debugging;
using Ironbrew3.Core.Obfuscator.IR;
using Loretta.CodeAnalysis;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>Per build VM plan produced by <see cref="PolymorphicVm"/>.</summary>
internal sealed class PolymorphicVmPlan
{
    public bool DynamicKeys;
    public bool HandlerSplitting;
    public bool IntegrityChecks;
    public bool AntiTamper;
    public bool Shell;

    /// <summary>How many buckets the handler dispatch is split into (1 = classic single tree).</summary>
    public int HandlerSplitModulus = 1;

    /// <summary>Extra decoy handlers generated for this build.</summary>
    public int ExtraDecoyHandlers;

    /// <summary>Rotating XOR keys applied to the serialized bytecode.</summary>
    public int[] KeySchedule = [];

    /// <summary>Dispatch guard expression, always true, evaluated before the handler tree.</summary>
    public string DispatchGuard = string.Empty;
}

/// <summary>
/// Polymorphic / dynamic VM layer.
///
/// Everything here is derived from a fresh per-build seed, so two builds of the same script share no
/// opcode ids, no bytecode cipher, no dispatch layout and no handler positions:
///
///  * opcode id rotation - every handler enum is renumbered through a build specific permutation,
///  * handler splitting - the binary tree dispatcher is split into N buckets plus a bucket selector,
///    which removes the single "compare enum against 250 constants" shape a lifter looks for,
///  * dispatch guard - an opaque predicate in front of the tree with a trap branch,
///  * dynamic key schedule - the serialized bytecode is XORed with a rotating key table that only
///    exists as data in the generated script,
///  * decoy handlers - extra never-firing handlers,
///  * integrity checks - bytecode self checksumming verified at several points (see
///    <see cref="VmMacroTemplates"/>).
/// </summary>
internal static class PolymorphicVm
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_VMP);
    public static bool DynamicKeys => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_DYNAMIC_KEYS);
    public static bool IntegrityChecks => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_INTEGRITY_CHECKS);
    public static bool AntiTamper => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_ANTI_TAMPER);

    public static PolymorphicVmPlan Create(List<Virtual> virtuals)
    {
        var plan = new PolymorphicVmPlan
        {
            DynamicKeys = DynamicKeys,
            HandlerSplitting = Enabled,
            IntegrityChecks = IntegrityChecks,
            AntiTamper = AntiTamper,
            Shell = Enabled
        };

        if (plan.HandlerSplitting && virtuals.Count >= 8)
            plan.HandlerSplitModulus = 2 + Ib3Random.GetInt32(0, 3); // 2..4

        plan.ExtraDecoyHandlers = plan.HandlerSplitting ? Ib3Random.GetInt32(16, 49) : 0;

        if (plan.DynamicKeys)
        {
            plan.KeySchedule = new int[4 + Ib3Random.GetInt32(0, 5)];
            for (var i = 0; i < plan.KeySchedule.Length; i++)
                plan.KeySchedule[i] = Ib3Random.GetInt32(1, 256);
        }

        plan.DispatchGuard = plan.HandlerSplitting
            ? "bit_lib.band(enum, 0) == 0"
            : string.Empty;

        return plan;
    }

    /// <summary>
    /// Renumbers every handler through a build specific permutation. Serializer and dispatcher both
    /// read <see cref="Virtual.Enum"/>, so rotating the value here is enough.
    ///
    /// The modulus MUST exceed every assigned enum. A fixed 250 was enough for the small scripts the
    /// free pipeline was built around, but a double-VM second pass lifts a generated bootstrap that
    /// uses every Luau opcode; with decoys that is 280+ handlers. Folding those back into [0,250)
    /// made 30+ distinct handlers share an id, so the serializer emitted the wrong dispatcher id and
    /// the VM jumped into an unrelated handler ("attempt to index function with number" / arithmetic
    /// on nil). Enums travel as 4-byte ints, so a large prime keeps the rotation a true permutation.
    /// </summary>
    private const int EnumRotationModulus = Ib3Random.EnumSpace;

    public static int RotateOpcodeIds(Module module, List<Virtual> virtuals, HashSet<int> existingEnumMapping)
    {
        if (!Enabled || virtuals.Count == 0)
            return 0;

        var offset = Ib3Random.GetInt32(1, 200);

        foreach (var @virtual in virtuals)
            @virtual.Enum = (@virtual.Enum + offset) % EnumRotationModulus;

        /* Instructions that pinned a handler id (super opcodes, CFF states) move with the rotation. */
        foreach (var prototype in module.Prototypes)
        {
            if (prototype.Instructions is null) continue;

            foreach (var instruction in prototype.Instructions)
            {
                if (instruction.EnumOverride is { } pinned)
                    instruction.EnumOverride = (pinned + offset) % EnumRotationModulus;
            }
        }

        foreach (var @virtual in virtuals)
            existingEnumMapping.Add(@virtual.Enum);

        return offset;
    }

    /// <summary>Builds the handler dispatcher, optionally split into buckets with an opaque guard.</summary>
    public static string BuildDispatcher(List<Virtual> virtuals, PolymorphicVmPlan plan)
    {
        if (plan.HandlerSplitModulus <= 1 && plan.DispatchGuard.Length == 0)
            return BinarySearchTreeBuilder.CreateBinarySearchTree(virtuals).NormalizeWhitespace().ToFullString();

        if (plan.HandlerSplitModulus <= 1)
        {
            return $@"
if {plan.DispatchGuard} then
{BinarySearchTreeBuilder.CreateBinarySearchTree(virtuals).NormalizeWhitespace().ToFullString()}
else
    while true do
    end
end
";
        }

        var builder = new StringBuilder();
        builder.Append("local ib_bucket = enum % ").Append(plan.HandlerSplitModulus).Append('\n');

        if (plan.DispatchGuard.Length > 0)
            builder.Append("if ").Append(plan.DispatchGuard).Append(" then\n");

        for (var bucket = 0; bucket < plan.HandlerSplitModulus; bucket++)
        {
            var subset = virtuals.Where(v => v.Enum % plan.HandlerSplitModulus == bucket).ToList();

            builder.Append(bucket == 0 ? "if ib_bucket == 0 then\n" : $"elseif ib_bucket == {bucket} then\n");

            if (subset.Count == 0)
            {
                builder.Append("    while true do\n    end\n");
                continue;
            }

            builder.Append(BinarySearchTreeBuilder.CreateBinarySearchTree(subset).NormalizeWhitespace().ToFullString());
            builder.Append('\n');
        }

        builder.Append("end\n");

        if (plan.DispatchGuard.Length > 0)
            builder.Append("else\n    while true do\n    end\nend\n");

        return builder.ToString();
    }

    /// <summary>
    /// Re-ciphers the serialized bytecode with the build key schedule. The generated decoder applies
    /// the inverse rotation, so the plain byte stream never appears in the script.
    /// </summary>
    public static string RekeyHex(string hex, int[] keys)
    {
        if (keys.Length == 0 || hex.Length < 2)
            return hex;

        var builder = new StringBuilder(hex.Length);

        for (var i = 0; i + 1 < hex.Length; i += 2)
        {
            var value = Convert.ToInt32(hex.Substring(i, 2), 16);
            value ^= keys[(i / 2) % keys.Length];
            builder.Append(value.ToString("X2"));
        }

        return builder.ToString();
    }

    /// <summary>Checksum over the decoded byte stream, mirroring VmMacroTemplates.IntegrityGuard.</summary>
    public static int ChecksumBytes(string hex)
    {
        var sum = 17;

        for (var i = 0; i + 1 < hex.Length; i += 2)
        {
            var value = Convert.ToInt32(hex.Substring(i, 2), 16);
            sum = (int)(((long)sum * 31 + value) % 0x7FFFFFFF);
        }

        return sum;
    }

    /// <summary>
    /// Renders the ciphered image as a Lua table of byte values.
    ///
    /// A byte table beats every string encoding here: the bootstrap can rebuild the image with one
    /// string_char per 64 byte chunk and no per-character callback, and it costs no escaping rules. When
    /// a key schedule is present every entry is already XORed with the rotating key the decoder undoes.
    /// </summary>
    public static string BytesToLuaTable(string hex, int[] keys)
    {
        var bytes = HexToBytes(hex);
        var builder = new StringBuilder(bytes.Length * 4 + 8);
        builder.Append('{');

        for (var i = 0; i < bytes.Length; i++)
        {
            if (i > 0) builder.Append(',');
            var value = keys.Length > 0 ? bytes[i] ^ keys[i % keys.Length] : bytes[i];
            builder.Append(value);
        }

        builder.Append('}');
        return builder.ToString();
    }

    /// <summary>Decodes the serializer's hex form into raw bytes.</summary>
    public static byte[] HexToBytes(string hex)
    {
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i + 1 < hex.Length; i += 2)
            bytes[i / 2] = (byte)Convert.ToInt32(hex.Substring(i, 2), 16);

        return bytes;
    }

    /// <summary>
    /// Checksum of a few sampled windows of the decoded image. The periodic integrity check uses it:
    /// hashing the whole image on every checkpoint is quadratic in the image size and dominated the
    /// runtime of large payloads.
    /// </summary>
    public static int SampleChecksum(string hex, int[] offsets, int window)
    {
        unchecked
        {
            var sum = 17;
            foreach (var offset in offsets)
            {
                for (var k = 0; k < window; k++)
                {
                    var index = (offset - 1 + k) * 2;
                    if (index + 1 >= hex.Length) continue;

                    var value = Convert.ToInt32(hex.Substring(index, 2), 16);
                    sum = (int)(((long)sum * 31 + value) % 0x7FFFFFFF);
                }
            }

            return sum;
        }
    }

    /// <summary>Checksum used by the integrity guard, computed over the ciphered bytecode.</summary>
    public static int Checksum(string hex)
    {
        unchecked
        {
            var sum = 17;
            for (var i = 0; i < hex.Length; i++)
                sum = (int)(((long)sum * 31 + hex[i]) % 0x7FFFFFFF);

            return sum;
        }
    }
}
