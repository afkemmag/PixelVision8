using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PixelVision8.Player;
using Xunit;

namespace PixelVision8.CompatibilityTests;

/// <summary>
///     Pins the sfxr synthesizer that renders sound effects to 8-bit WAV bytes before they are handed to
///     MonoGame's SoundEffect.FromStream. Only the CPU synthesis is covered: decoding by MonoGame, OpenAL
///     playback, pitch changes on SoundEffectInstance and the actual audio device are not. Noise uses an
///     unseeded static Random, and vibrato uses Math.Sin, so those are covered structurally only.
/// </summary>
public class PlatformAudioTests
{
    [Theory]
    [InlineData("square (default)", "0,,.0185,.4397,.1783,.8434,,,,,,,,,,,,,1,,,,,.5", 0, "1611", "1053A475F4DFA01F0839A5FB4CD8639A9E799F11FCF5F2F578EB5309EB0F7EF1")]
    [InlineData("saw", "1,,.2,,.3,.5,,,,,,,,,,,,,1,,,,,.5", 0, "6505", "4C97B2FF96E7DFD11064DE89DDDF2568140F5F5FDF12CBB5B9346D21442F590F")]
    [InlineData("sine slide", "2,,.2,,.3,.4,,.2,,,,,,,,,,,1,,,,,.5", 0, "6505", "90BB8A30E7249C61985BC79238E94E89728A6FC4E0201E8AE4F023E3DBF80DE1")]
    [InlineData("triangle arpeggio", "4,.05,.1,.3,.2,.6,.2,-.2,,,,.4,.5,,,,,,1,,,,,.5", 0, "2630", "1EB95B5D0EE90506DBDC9959C000D629309BCB05BD57D90434FD45E6CC54791D")]
    [InlineData("square filters phaser repeat", "0,,.15,.2,.3,.45,,.1,,,,,,.3,.1,.4,.2,-.1,.7,.1,.3,.1,.05,.5", 0, "5630", "1C6425F8463D7D313C936F3B3E7BC90DA26BE89084B1CD8FBD1D377A456AD0FA")]
    [InlineData("pitched square", "0,,.0185,.4397,.1783,.8434,,,,,,,,,,,,,1,,,,,.5", 0.1266f, "1611", "23350FA4597774AE6DA29A15869475986758F0E093EF0690EFABD40B98E8CCAB")]
    public void SfxrRendersDeterministicWavBytes(string label, string param, float frequency, string expectedSamples,
        string expectedHash)
    {
        var first = Render(param, frequency);
        var second = Render(param, frequency);
        Assert.Equal(first, second);

        var samples = AssertWavHeader(first);
        var actual = Convert.ToHexString(SHA256.HashData(first));
        Assert.True(expectedSamples == samples.ToString(CultureInfo.InvariantCulture) && expectedHash == actual,
            $"{label}: expected {expectedSamples} samples / {expectedHash}; rendered {samples} / {actual}");
    }

    [Fact]
    public void NoiseRendersAValidWavOfStableLength()
    {
        const string noise = "3,,.2,.3,.3,.5,,,,,,,,,,,,,1,,,,,.5";
        var first = Render(noise, 0);
        var second = Render(noise, 0);

        // SoundData uses a process-wide unseeded Random for the noise buffer, so only the shape is stable.
        Assert.Equal(first.Length, second.Length);
        var samples = AssertWavHeader(first);
        Assert.Equal(6505, samples);
        Assert.Contains(first.Skip(44), b => b != 128);
    }

    [Fact]
    public void SfxrParameterStringsRoundTrip()
    {
        WithInvariantCulture(() =>
        {
            Assert.Equal(SoundData.DEFAULT_SOUND_PARAM, SoundData.Empty().param);
            var data = new SoundData("fixture", "4,.05,.1,.3,.2,.6,.2,-.2,,,,.4,.5,,,,,,1,,,,,.5");
            Assert.Equal(WaveType.Triangle, data.waveType);
            Assert.Equal(-0.2f, data.slide);
            Assert.Equal("4,.05,.1,.3,.2,.6,.2,-.2,,,,.4,.5,,,,,,1,,,,,.5", data.param);
            // Malformed strings fall back to sfxr defaults rather than throwing.
            Assert.Equal("0,,.3,,.4,.3,,,,,,,,,,,,,1,,,,,.5", new SoundData("bad", "1,2,3").param);
        });
    }

    private static byte[] Render(string param, float frequency) => WithInvariantCulture(() =>
    {
        var data = new SoundData("fixture", param);
        if (frequency != 0) data.startFrequency = frequency;
        var channel = new SoundChannel { parameters = data };
        return channel.GenerateWav();
    });

    private static int AssertWavHeader(byte[] wav)
    {
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
        Assert.Equal("WAVEfmt ", Encoding.ASCII.GetString(wav, 8, 8));
        Assert.Equal(16, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(16)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(20))); // PCM
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22))); // mono
        Assert.Equal(22050, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(22050, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(28))); // bytes/sec
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(32))); // block align
        Assert.Equal(8, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34))); // bits
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));
        var size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40));
        Assert.Equal(wav.Length - 44, size);
        return size;
    }

    private static T WithInvariantCulture<T>(Func<T> action)
    {
        // SoundData parses/formats its parameter string with the current culture.
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            return action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void WithInvariantCulture(Action action) => WithInvariantCulture(() =>
    {
        action();
        return 0;
    });
}
