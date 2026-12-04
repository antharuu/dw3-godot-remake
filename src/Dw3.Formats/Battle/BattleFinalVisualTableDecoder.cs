using System.Buffers.Binary;

namespace Dw3.Formats.Battle;

/// <summary>Reads bounded effect and element visual tables from the supported battle overlay.</summary>
public static class BattleFinalVisualTableDecoder
{
    private const int EffectOffset = 0x4F30;
    private const int ElementOffset = 0x4F84;
    private const int EffectCount = 7;
    private const int ElementCount = 8;

    /// <summary>Decodes the two tables, validating bounds, terminators and unique byte-sized keys.</summary>
    /// <param name="overlay">Overlay bytes obtained from the supported user disc.</param>
    /// <returns>Both ordered tables without their terminal rows.</returns>
    /// <exception cref="FormatException">A table is truncated, unterminated or contains invalid keys.</exception>
    public static BattleFinalVisualTables Decode(byte[] overlay)
    {
        ArgumentNullException.ThrowIfNull(overlay);
        if (overlay.Length < ElementOffset + (ElementCount * 16))
        {
            throw new FormatException("Final visual tables are truncated.");
        }

        var effects = new List<BattleFinalEffectVisual>();
        var elements = new List<BattleFinalElementVisual>();
        ReadEffects(overlay, effects);
        ReadElements(overlay, elements);
        return new BattleFinalVisualTables(effects, elements);
    }

    /// <summary>Reads bounded effect rows.</summary>
    /// <param name="data">Overlay bytes.</param>
    /// <param name="rows">Destination rows.</param>
    private static void ReadEffects(byte[] data, List<BattleFinalEffectVisual> rows)
    {
        var keys = new HashSet<int>();
        for (int i = 0; i < EffectCount; i++)
        {
            int offset = EffectOffset + (i * 12);
            int key = Read(data, offset);
            if (key == -1)
            {
                return;
            }

            ValidateKey(key, keys);
            rows.Add(new BattleFinalEffectVisual(key, Read(data, offset + 4), Read(data, offset + 8)));
        }

        throw new FormatException("Effect visual table lacks a terminator.");
    }

    /// <summary>Reads bounded element rows.</summary>
    /// <param name="data">Overlay bytes.</param>
    /// <param name="rows">Destination rows.</param>
    private static void ReadElements(byte[] data, List<BattleFinalElementVisual> rows)
    {
        var keys = new HashSet<int>();
        for (int i = 0; i < ElementCount; i++)
        {
            int offset = ElementOffset + (i * 16);
            int key = Read(data, offset);
            if (key == -1)
            {
                return;
            }

            ValidateKey(key, keys);
            rows.Add(new BattleFinalElementVisual(key, Read(data, offset + 4), Read(data, offset + 8), Read(data, offset + 12)));
        }

        throw new FormatException("Element visual table lacks a terminator.");
    }

    /// <summary>Rejects duplicate keys and values outside the technique's byte-sized key domain.</summary>
    /// <param name="key">Key to check.</param>
    /// <param name="keys">Keys already encountered.</param>
    private static void ValidateKey(int key, HashSet<int> keys)
    {
        if ((uint)key > byte.MaxValue || !keys.Add(key))
        {
            throw new FormatException("Invalid or duplicate final visual key.");
        }
    }

    /// <summary>Reads a little-endian signed value from a previously bounded table.</summary>
    /// <param name="data">Overlay bytes.</param>
    /// <param name="offset">Offset within the overlay.</param>
    /// <returns>The signed value.</returns>
    private static int Read(byte[] data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset, sizeof(int)));
}
