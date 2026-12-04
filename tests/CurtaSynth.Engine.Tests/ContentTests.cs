using CurtaSynth.Content;

namespace CurtaSynth.Engine.Tests;

public class ContentTests
{
    [Fact]
    public void Wav_RoundTripsFloat()
    {
        string path = Path.Combine(Path.GetTempPath(), $"curtasynth-{Guid.NewGuid():N}.wav");
        try
        {
            float[] samples = [0f, 0.5f, -0.25f, 1f, -1f];
            WavFile.WriteMonoFloat(path, samples, 44100);
            WavData read = WavFile.Read(path);
            Assert.Equal(44100, read.SampleRate);
            Assert.Equal(samples, read.Samples);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Wav_Reads16BitStereoAsMono()
    {
        // Two frames of stereo 16-bit: (16384, -16384) and (32767, 32767).
        byte[] data = [0x00, 0x40, 0x00, 0xC0, 0xFF, 0x7F, 0xFF, 0x7F];
        byte[] wav = [.. Header(1, 2, 48000, 16, data.Length), .. data];
        WavData read = WavFile.Read(wav);
        Assert.Equal(2, read.Samples.Length);
        Assert.Equal(0f, read.Samples[0], 4);
        Assert.Equal(32767f / 32768f, read.Samples[1], 4);
    }

    private static byte[] Header(short format, short channels, int rate, short bits, int dataBytes)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write("RIFF"u8); w.Write(36 + dataBytes); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write(format); w.Write(channels); w.Write(rate);
        w.Write(rate * channels * bits / 8); w.Write((short)(channels * bits / 8)); w.Write(bits);
        w.Write("data"u8); w.Write(dataBytes);
        return ms.ToArray();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(7)]
    public void Wavetable_LevelsAreBandLimited(int level)
    {
        // A naive square wave has energy at every odd harmonic; each level must cut it off at its limit.
        var square = new float[Wavetable.FrameSize];
        for (int i = 0; i < square.Length; i++) square[i] = i < square.Length / 2 ? 1 : -1;
        Wavetable table = Wavetable.FromFrames("SQ", [square]);

        float[] t = table.Level(0, level);
        int size = Wavetable.LevelSize(level);
        int limit = Wavetable.MaxHarmonics(level);
        for (int k = 1; k < size / 2; k++)
        {
            double re = 0, im = 0;
            for (int n = 0; n < size; n++)
            {
                re += t[n] * Math.Cos(2 * Math.PI * k * n / size);
                im -= t[n] * Math.Sin(2 * Math.PI * k * n / size);
            }
            double magnitude = Math.Sqrt(re * re + im * im) / size;
            if (k > limit) Assert.True(magnitude < 1e-4, $"harmonic {k} leaked ({magnitude}) above limit {limit}");
            if (k == 1) Assert.True(magnitude > 0.1);
        }
        Assert.Equal(t[0], t[size]); // guard sample
    }

    [Fact]
    public void Wavetable_LevelForKeepsHarmonicsBelowNyquist()
    {
        foreach (double hz in new[] { 20.0, 110, 440, 1760, 7040, 15000 })
        {
            double inc = hz / 48000;
            int level = Wavetable.LevelFor(inc);
            Assert.True(Wavetable.MaxHarmonics(level) * hz <= 24000 || level == Wavetable.MipLevels - 1, $"{hz} Hz aliases at level {level}");
            if (level > 0) Assert.True(Wavetable.MaxHarmonics(level - 1) * hz > 24000, $"{hz} Hz is darker than it needs to be");
        }
    }

    [Fact]
    public void BuiltIns_ArePresentAndSane()
    {
        ContentLibrary lib = ContentLibrary.BuiltIn;
        Assert.True(lib.Wavetables.Count >= 6);
        Assert.True(lib.Samples.Count >= 4);
        for (int i = 0; i < lib.Samples.Count; i++)
        {
            SampleSource s = lib.Samples.Get(i)!;
            Assert.True(s.Seconds > 1);
            Assert.InRange(s.Data.Max(MathF.Abs), 0.5f, 1f);
        }
    }

    [Fact]
    public void Load_FromMissingFolder_IsJustBuiltIns()
    {
        ContentLibrary lib = ContentLibrary.Load(Path.Combine(Path.GetTempPath(), $"nope-{Guid.NewGuid():N}"));
        Assert.Equal(ContentLibrary.BuiltIn.Wavetables.Count, lib.Wavetables.Count);
        Assert.Empty(lib.Warnings);
    }

    [Fact]
    public void Load_PicksUpUserWavetablesAndSamples()
    {
        string root = Directory.CreateTempSubdirectory("curtasynth-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Wavetables"));
            Directory.CreateDirectory(Path.Combine(root, "Samples", "Field"));
            var cycle = Enumerable.Range(0, 4096).Select(i => MathF.Sin(i * MathF.PI / 1024)).ToArray(); // two 2048 frames
            WavFile.WriteMonoFloat(Path.Combine(root, "Wavetables", "Mine.wav"), cycle, 48000);
            WavFile.WriteMonoFloat(Path.Combine(root, "Samples", "Field", "Cicadas.wav"), cycle, 48000);

            ContentLibrary lib = ContentLibrary.Load(root);
            Wavetable mine = lib.Wavetables[lib.Wavetables.Count - 1];
            Assert.Equal("Mine", mine.Name);
            Assert.Equal(2, mine.FrameCount);

            int idx = lib.Samples.Count - 1;
            Assert.Equal("Cicadas", lib.Samples.Name(idx));
            Assert.Null(lib.Samples.Get(idx)); // lazy
            lib.Samples.Request(idx);
            SpinWait.SpinUntil(() => lib.Samples.Get(idx) is not null, TimeSpan.FromSeconds(5));
            Assert.Equal(4096, lib.Samples.Get(idx)!.Data.Length);
        }
        finally
        {
            TempDirs.Delete(root);
        }
    }
}
