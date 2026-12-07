using System.Buffers.Binary;
using Clippings.Core.Helpers;

namespace Clippings.Core.Tests;

public sealed class AudioMixerTests
{
    [Fact]
    public void MixPcm16_SumsSamplesAndClampsOverflow()
    {
        var a = new byte[6];
        var b = new byte[6];
        var output = new byte[6];

        BinaryPrimitives.WriteInt16LittleEndian(a.AsSpan(0, 2), 1000);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(0, 2), 2500);

        BinaryPrimitives.WriteInt16LittleEndian(a.AsSpan(2, 2), 25000);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(2, 2), 20000);

        BinaryPrimitives.WriteInt16LittleEndian(a.AsSpan(4, 2), -25000);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(4, 2), -20000);

        AudioMixer.MixPcm16(a, b, output);

        Assert.Equal(3500, BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(0, 2)));
        Assert.Equal(short.MaxValue, BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(2, 2)));
        Assert.Equal(short.MinValue, BinaryPrimitives.ReadInt16LittleEndian(output.AsSpan(4, 2)));
    }
}
