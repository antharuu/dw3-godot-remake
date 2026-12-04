using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Dw3.Formats.Tests.Battle;

public sealed class BattleFinalVisualTableDecoderTests
{
    private const int EffectOffset = 0x4F30;
    private const int ElementOffset = 0x4F84;
    private const int OverlayLength = ElementOffset + (8 * 16);

    [Fact]
    public void ReadsBothSyntheticTablesAndPreservesSignedValues()
    {
        byte[] overlay = Fixture();
        Put(overlay, EffectOffset + 4, -1);
        Put(overlay, EffectOffset + 8, 201);
        Put(overlay, ElementOffset + 4, 203);
        Put(overlay, ElementOffset + 8, -1);
        Put(overlay, ElementOffset + 12, 205);

        JsonElement tables = Decode(overlay);
        JsonElement effects = tables.GetProperty("EffectVisuals");
        JsonElement elements = tables.GetProperty("ElementVisuals");
        Assert.Equal(6, effects.GetArrayLength());
        Assert.Equal(7, elements.GetArrayLength());
        Assert.Equal(10, effects[0].GetProperty("Effect").GetInt32());
        Assert.Equal(-1, effects[0].GetProperty("ScriptEffect").GetInt32());
        Assert.Equal(201, effects[0].GetProperty("ScriptSound").GetInt32());
        Assert.Equal(30, elements[0].GetProperty("Element").GetInt32());
        Assert.Equal(203, elements[0].GetProperty("ScriptEffect").GetInt32());
        Assert.Equal(-1, elements[0].GetProperty("ScriptSound").GetInt32());
        Assert.Equal(205, elements[0].GetProperty("ScriptStage").GetInt32());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(EffectOffset + 6)]
    [InlineData(ElementOffset + (8 * 16) - 1)]
    public void RejectsTruncatedOverlay(int length)
    {
        AssertFormatFailure(Fixture()[..length]);
    }

    [Theory]
    [InlineData(EffectOffset, 12, 7)]
    [InlineData(ElementOffset, 16, 8)]
    public void RejectsMissingTerminator(int start, int stride, int count)
    {
        byte[] overlay = Fixture();
        Put(overlay, start + ((count - 1) * stride), 100);
        AssertFormatFailure(overlay);
    }

    [Theory]
    [InlineData(EffectOffset, 12)]
    [InlineData(ElementOffset, 16)]
    public void RejectsDuplicateKeys(int start, int stride)
    {
        byte[] overlay = Fixture();
        Put(overlay, start + stride, BinaryPrimitives.ReadInt32LittleEndian(overlay.AsSpan(start)));
        AssertFormatFailure(overlay);
    }

    [Theory]
    [InlineData(EffectOffset, -2)]
    [InlineData(EffectOffset, 256)]
    [InlineData(ElementOffset, -2)]
    [InlineData(ElementOffset, 256)]
    public void RejectsKeysOutsideByteRangeExceptTerminator(int start, int key)
    {
        byte[] overlay = Fixture();
        Put(overlay, start, key);
        AssertFormatFailure(overlay);
    }

    private static byte[] Fixture()
    {
        byte[] overlay = new byte[OverlayLength];
        for (int i = 0; i < 6; i++)
        {
            Put(overlay, EffectOffset + (i * 12), 10 + i);
        }

        Put(overlay, EffectOffset + (6 * 12), -1);
        for (int i = 0; i < 7; i++)
        {
            Put(overlay, ElementOffset + (i * 16), 30 + i);
        }

        Put(overlay, ElementOffset + (7 * 16), -1);
        return overlay;
    }

    private static void Put(byte[] bytes, int offset, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset, sizeof(int)), value);

    private static JsonElement Decode(byte[] overlay)
    {
        Type? decoder = Type.GetType("Dw3.Formats.Battle.BattleFinalVisualTableDecoder, Dw3.Formats");
        Assert.NotNull(decoder);
        MethodInfo? method = decoder.GetMethod("Decode", BindingFlags.Public | BindingFlags.Static, [typeof(byte[])]);
        Assert.NotNull(method);
        object? decoded = method.Invoke(null, [overlay]);
        Assert.NotNull(decoded);
        return JsonSerializer.SerializeToElement(decoded);
    }

    private static void AssertFormatFailure(byte[] overlay)
    {
        TargetInvocationException exception = Assert.Throws<TargetInvocationException>(() => Decode(overlay));
        Assert.IsType<FormatException>(exception.InnerException);
    }
}
