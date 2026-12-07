using System.Buffers.Binary;

namespace Clippings.Core.Helpers;

public static class AudioMixer
{
    public static void MixPcm16(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second, Span<byte> destination)
    {
        var length = Math.Min(Math.Min(first.Length, second.Length), destination.Length) & ~1;
        for (var i = 0; i < length; i += 2)
        {
            var sampleA = BinaryPrimitives.ReadInt16LittleEndian(first.Slice(i, 2));
            var sampleB = BinaryPrimitives.ReadInt16LittleEndian(second.Slice(i, 2));
            var sum = Math.Clamp(sampleA + sampleB, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(destination.Slice(i, 2), (short)sum);
        }
    }
}
