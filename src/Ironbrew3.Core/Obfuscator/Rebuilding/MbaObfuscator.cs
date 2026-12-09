// This file is a part of the Ironbrew3 obfuscation software, see LICENSE for details. 
using System.Security.Cryptography;
using Ironbrew3.Core.Obfuscator.IR;

namespace Ironbrew3.Core.Obfuscator.Rebuilding;

/// <summary>Per build keys for the MBA layer.</summary>
internal sealed class MbaSchedule
{
    public int AuxKey;
    public int StringKey;

    public uint Encode(uint value) => unchecked(value + (uint)AuxKey);
}

/// <summary>
/// Mixed Boolean-Arithmetic pass.
///
/// The VM keeps all of its bookkeeping in 32 bit lanes, so operand and key material can be pushed
/// through MBA identities without changing behaviour. Concretely this pass:
///
///  * re-encodes every instruction aux value as <c>aux + K</c>, decoded in the deserializer with the
///    subtraction identity <c>a - b == (a xor b) - 2 * ((not a) and b)</c> (see <see cref="MbaRewriter"/>),
///  * swaps the VM's <c>bitwise_xor</c> for its MBA form, which is what string and constant keys go
///    through, and
///  * supplies the CFF state transition/dispatch arithmetic so <see cref="StateMachineCFO"/> can
///    verify a state without ever emitting a plain <c>+</c>, <c>^</c> or <c>*</c>.
/// </summary>
internal static class MbaObfuscator
{
    public static bool Enabled => FeatureFlag.IsEnabled(Feature.FREE_VERSION_GENERATES_MBA);

    private static void SetAux(MbaSchedule schedule, IList<AuxValue>? aux)
    {
        if (aux is null) return;

        foreach (var value in aux)
            value.Value = schedule.Encode(value.Value);
    }

    /// <summary>
    /// Encodes every aux value in the module and returns the schedule, or <c>null</c> when the
    /// feature is off. Must run after <c>PrepareForLua</c> (which writes constant indices into the
    /// aux slots) and before <c>Serializer.Serialize</c>.
    /// </summary>
    public static MbaSchedule? Apply(Module module)
    {
        if (!Enabled)
            return null;

        var schedule = new MbaSchedule
        {
            AuxKey = Ib3Random.GetInt32(1, 0x7FFFFF),
            StringKey = Ib3Random.GetInt32(1, 0xFFFF)
        };

        /* The encoding itself happens exactly once, in <see cref="Serializer.Serialize"/>: that is the
           single point every aux word (including the payload of a super instruction, which is created
           after this method runs) passes through. Encoding here as well would add the key twice and the
           deserializer's single subtraction would leave every constant index off by K. */
        return schedule;
    }

    private static uint U32(ulong value) => unchecked((uint)value);

    public static uint Add(uint a, uint b) => unchecked(a + b);

    public static uint Sub(uint a, uint b) => unchecked(a - b);

    public static uint Xor(uint a, uint b) => a ^ b;

    /// <summary>
    /// The single source of truth for the CFF state transition. <see cref="MbaRewriter.StateMix"/>
    /// is the Lua rendering of exactly these four branches.
    /// </summary>
    public static uint Mix(uint vstate, int variant, int a, int d)
    {
        unchecked
        {
            var ua = (uint)a;
            var ud = (uint)d;

            switch (variant)
            {
                case 0:
                    return U32((ulong)vstate * ua + ud);

                case 1:
                    return U32((ulong)(vstate ^ ud) + ua);

                case 2:
                    return U32((ulong)(vstate + ua) * ud);

                default:
                    return U32((ulong)(vstate + ua) ^ ud);
            }
        }
    }

    public static uint Seed(uint a, uint d) => unchecked(((a & 0xFFFF) << 16) | (d & 0xFFFF));
}
