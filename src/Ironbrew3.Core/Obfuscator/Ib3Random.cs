// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 

using System.Security.Cryptography;

namespace Ironbrew3.Core;

/// <summary>
/// The single source of randomness for a build.
///
/// Normally every draw comes from <see cref="RandomNumberGenerator"/>, so two builds of the same
/// script differ in every pass that randomises layout (opcode ids, key schedules, shuffled pass
/// order, chunk extraction, ...). That is what a release wants — but it also makes a failing build
/// impossible to reproduce, which is how a sporadic VM miscompile turns into a week of guessing.
///
/// With <c>IB3_SEED=&lt;n&gt;</c> every draw instead comes from a small, fast LCG, so the same seed and
/// the same input produce a byte identical build. The obfuscation quality does not change: the
/// schedule is still per-build and unpredictable without the seed.
/// </summary>
public static class Ib3Random
{
    /// <summary>
    /// Size of the dispatcher-id space. Every handler, opaque-jumper state and CFF state draws a
    /// unique id from this range. It used to be 250, which is smaller than the handler count of a
    /// double-VM second pass (a generated bootstrap uses every Luau opcode plus decoys): the
    /// rejection-sampling loops then spun forever and the VMP rotation folded distinct handlers onto
    /// the same id. 4096 is well above any realistic handler count yet small enough that the
    /// dispatcher's decoy gap-filling stays linear in this space rather than in the id magnitude.
    /// </summary>
    public const int EnumSpace = 4096;

    private static bool _initialised;
    private static uint _state;

    public static bool Deterministic { get; private set; }

    private static void Initialise()
    {
        if (_initialised) return;
        _initialised = true;

        var raw = Environment.GetEnvironmentVariable("IB3_SEED");

        if (raw is { Length: > 0 } && uint.TryParse(raw, out var seed))
        {
            _state = seed == 0 ? 0x9E3779B9u : seed;
            Deterministic = true;
        }
        else
        {
            _state = (uint)Ib3Random.GetInt32(1, int.MaxValue);
        }
    }

    public static int GetInt32(int maxValue) => GetInt32(0, maxValue);

    private const string LowerAlpha = "abcdefghijklmnopqrstuvwxyz";
    private const string MixedAlpha = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

    /// <summary>
    /// A short random Lua identifier, used for the generated (non user facing) names that must not
    /// look like the descriptive names in the templates: the carrier entry field, the poison flag.
    /// First character is always a letter, so the result is always a valid identifier.
    /// </summary>
    public static string RandomIdentifier(int length)
    {
        if (length < 1) length = 1;
        var builder = new System.Text.StringBuilder(length);
        builder.Append(LowerAlpha[GetInt32(LowerAlpha.Length)]);
        for (var i = 1; i < length; i++)
            builder.Append(MixedAlpha[GetInt32(MixedAlpha.Length)]);

        return builder.ToString();
    }

    /// <summary>A short random lowercase alphanumeric string (used for sentinels and keys).</summary>
    public static string RandomString(int length)
    {
        if (length < 1) length = 1;
        var builder = new System.Text.StringBuilder(length);
        for (var i = 0; i < length; i++)
            builder.Append(MixedAlpha[GetInt32(MixedAlpha.Length)]);

        return builder.ToString();
    }

    public static int GetInt32(int minValue, int maxValue)
    {
        Initialise();

        if (maxValue <= minValue)
            return minValue;

        _state = unchecked(_state * 1664525u + 1013904223u);
        var span = (uint)(maxValue - minValue);
        return minValue + (int)((_state >> 8) % span);
    }
}
