using System.Buffers.Binary;
using ShiftNote.Client;
using Xunit;

namespace ShiftNote.Host.Tests;

public sealed class EmbeddedAssetsTests
{
    [Fact]
    public void NotificationSound_IsEmbeddedValidPcmChime()
    {
        var wav = EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName);

        Assert.NotNull(wav);
        Assert.True(wav!.Length > 44);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", System.Text.Encoding.ASCII.GetString(wav, 12, 4));

        var format = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20, 2));
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(22, 2));
        var sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(24, 4));
        var bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(34, 2));

        Assert.Equal(1, format);
        Assert.Equal(1, channels);
        Assert.Equal(44100u, sampleRate);
        Assert.Equal(16, bitsPerSample);

        Assert.Equal("data", System.Text.Encoding.ASCII.GetString(wav, 36, 4));
        var dataSize = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40, 4));
        Assert.Equal(wav.Length - 44, dataSize);

        var sampleCount = dataSize / 2;
        var durationSeconds = sampleCount / (double)sampleRate;
        Assert.InRange(durationSeconds, 0.8, 1.2);

        double sumSquares = 0;
        var peak = 0;
        for (var i = 0; i < sampleCount; i++)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2, 2));
            peak = Math.Max(peak, Math.Abs((int)sample));
            sumSquares += (sample / 32767.0) * (sample / 32767.0);
        }

        // v0.3: звук заменён на более тихий мягкий «динь-дон» (A5 -> E5): пик ~0.26 FS (~-11.7 dBFS),
        // старый сигнал был ~0.80 FS (-1.9 dBFS) и звучал слишком громко. Громкость дополнительно
        // регулируется персональной настройкой «Громкость звука» (0..100).
        var rms = Math.Sqrt(sumSquares / sampleCount);
        Assert.InRange(peak / 32767.0, 0.15, 0.40);
        Assert.True(rms > 0.03, $"Слишком тихий сигнал: RMS={rms:F3}");

        // плавные фронты: первый и последний сэмплы около нуля, без щелчка
        var first = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44, 2)));
        var last = Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + (sampleCount - 1) * 2, 2)));
        Assert.InRange(first, 0, 200);
        Assert.InRange(last, 0, 200);
    }

    [Fact]
    public void EmbeddedAssets_ArePresent()
    {
        Assert.NotNull(EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName));
        Assert.NotNull(EmbeddedAssets.Read(EmbeddedAssets.IconResourceName));
    }

    [Fact]
    public void AppIcon_IsMultisizeUfanetIcon()
    {
        var ico = EmbeddedAssets.Read(EmbeddedAssets.IconResourceName);
        Assert.NotNull(ico);

        var count = BinaryPrimitives.ReadUInt16LittleEndian(ico!.AsSpan(4, 2));
        Assert.Equal(4, count);

        var sizes = new List<int>();
        for (var i = 0; i < count; i++)
        {
            var width = ico[6 + i * 16];
            sizes.Add(width == 0 ? 256 : width);
        }

        Assert.Equal(new[] { 16, 32, 48, 256 }, sizes);

        // System.Drawing.Icon надёжно выбирает кадры 16/32/48; 256-кадр нужен shell/Explorer
        foreach (var size in new[] { 16, 32, 48 })
        {
            using var icon = AppIcon.Load(size);
            Assert.NotNull(icon);
            Assert.Equal(size, icon!.Width);
            Assert.Equal(size, icon.Height);
        }

        // 256-кадр хранится как PNG (стандарт ICO): проверяем сигнатуру и IHDR
        var entry = 6 + 3 * 16;
        var length = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(entry + 8, 4));
        var offset = BinaryPrimitives.ReadInt32LittleEndian(ico.AsSpan(entry + 12, 4));
        var png = ico.AsSpan(offset, length);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8].ToArray());
        Assert.Equal(256u, BinaryPrimitives.ReadUInt32BigEndian(png.Slice(16, 4)));
        Assert.Equal(256u, BinaryPrimitives.ReadUInt32BigEndian(png.Slice(20, 4)));

        using var fallback = AppIcon.Load(256);
        Assert.NotNull(fallback);
    }

    [Fact]
    public void NotificationSound_Play_DoesNotThrow()
    {
        var exception = Record.Exception(() => NotificationSound.Play(100));
        Assert.Null(exception);
    }

    [Fact]
    public void NotificationSound_ScaleWav_100_And_ClampedHigh_KeepDataBytes()
    {
        var wav = EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName)!;

        var full = NotificationSound.ScaleWav(wav, 100);
        Assert.Equal(wav, full);
        Assert.NotSame(wav, full);

        // >100 клэмпится к 100: громче полного уровня ассета не играем
        Assert.Equal(wav, NotificationSound.ScaleWav(wav, 250));
    }

    [Fact]
    public void NotificationSound_ScaleWav_50_HalvesAmplitude_AndKeepsHeader()
    {
        var wav = EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName)!;

        var scaled = NotificationSound.ScaleWav(wav, 50);

        Assert.Equal(wav.Length, scaled.Length);
        Assert.Equal(wav.AsSpan(0, 44).ToArray(), scaled.AsSpan(0, 44).ToArray());
        Assert.Equal(
            BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40, 4)),
            BinaryPrimitives.ReadInt32LittleEndian(scaled.AsSpan(40, 4)));

        var sourcePeak = 0;
        var scaledPeak = 0;
        for (var offset = 44; offset < wav.Length; offset += 2)
        {
            var source = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(offset, 2));
            var actual = BinaryPrimitives.ReadInt16LittleEndian(scaled.AsSpan(offset, 2));
            var expected = (int)Math.Round(source * 0.5, MidpointRounding.AwayFromZero);
            Assert.Equal(expected, actual);
            sourcePeak = Math.Max(sourcePeak, Math.Abs((int)source));
            scaledPeak = Math.Max(scaledPeak, Math.Abs((int)actual));
        }

        Assert.InRange(scaledPeak, sourcePeak / 2 - 1, sourcePeak / 2 + 1);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    public void NotificationSound_ScaleWav_ZeroOrNegative_IsSilence(int volume)
    {
        var wav = EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName)!;

        var scaled = NotificationSound.ScaleWav(wav, volume);

        Assert.Equal(wav.Length, scaled.Length);
        Assert.Equal(wav.AsSpan(0, 44).ToArray(), scaled.AsSpan(0, 44).ToArray());
        Assert.All(scaled.AsSpan(44).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void NotificationSound_ScaleWav_DoesNotMutateSource()
    {
        var wav = EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName)!;
        var snapshot = (byte[])wav.Clone();

        NotificationSound.ScaleWav(wav, 50);
        NotificationSound.ScaleWav(wav, 0);

        Assert.Equal(snapshot, wav);
    }

    [Fact]
    public void NotificationSound_ScaleWav_MalformedInput_ReturnsCopyUnchanged()
    {
        var garbage = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };

        var scaled = NotificationSound.ScaleWav(garbage, 50);

        Assert.Equal(garbage, scaled);
        Assert.NotSame(garbage, scaled);
        Assert.Throws<ArgumentNullException>(() => NotificationSound.ScaleWav(null!, 50));
    }

    [Fact]
    public void NotificationSound_ScaleWav_InvalidSignatureShortFmtNoDataOrEmptyData_ReturnsCopyUnchanged()
    {
        var badRiff = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000));
        "RIFX"u8.CopyTo(badRiff);

        var badWave = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000));
        "WAVX"u8.CopyTo(badWave.AsSpan(8));

        // fmt-чанк короче 16 байт — формат не читается
        var shortFmt = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000));
        BinaryPrimitives.WriteInt32LittleEndian(shortFmt.AsSpan(16, 4), 12);

        // fmt без data: id чанка data заменён на LIST, цикл доходит до конца файла
        var noData = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000));
        "LIST"u8.CopyTo(noData.AsSpan(noData.AsSpan().IndexOf("data"u8)));

        // пустой data-чанк (size = 0) — dataSize > 0 не выполняется
        var emptyData = BuildWav(format: 1, bitsPerSample: 16, data: Array.Empty<byte>());

        AssertUnchangedCopy(badRiff);
        AssertUnchangedCopy(badWave);
        AssertUnchangedCopy(shortFmt);
        AssertUnchangedCopy(noData);
        AssertUnchangedCopy(emptyData);
    }

    private static void AssertUnchangedCopy(byte[] wav)
    {
        var scaled = NotificationSound.ScaleWav(wav, 50);
        Assert.Equal(wav, scaled);
        Assert.NotSame(wav, scaled);
    }

    // Синтетика для веток TryFindDataChunk: реальный ассет и 8-байтный мусор их не покрывают.
    [Fact]
    public void NotificationSound_ScaleWav_OddDataSize_ScalesWholeSamples_AndKeepsPadByte()
    {
        // data = 1 сэмпл (2 байта) + 1 «хвостовой» байт: нечётный размер = pad-байт после чанка
        var data = new byte[] { 0x05, 0x00, 0x7F };
        var wav = BuildWav(format: 1, bitsPerSample: 16, data: data);
        var dataOffset = wav.AsSpan().IndexOf("data"u8) + 8;

        var scaled = NotificationSound.ScaleWav(wav, 50);

        Assert.Equal(wav.Length, scaled.Length);
        Assert.Equal(wav.AsSpan(0, dataOffset).ToArray(), scaled.AsSpan(0, dataOffset).ToArray());
        // 5 * 0.5 = 2.5 -> 3 (AwayFromZero); неполный сэмпл (0x7F) и pad-байт не трогаем
        Assert.Equal(3, BinaryPrimitives.ReadInt16LittleEndian(scaled.AsSpan(dataOffset, 2)));
        Assert.Equal(0x7F, scaled[dataOffset + 2]);
        Assert.Equal(0, scaled[dataOffset + 3]);
    }

    [Theory]
    [InlineData(3)] // нечётный размер чанка -> после него pad-байт
    [InlineData(4)] // чётный размер без pad
    public void NotificationSound_ScaleWav_ExtraChunkBetweenFmtAndData_IsSkipped(int extraLength)
    {
        var extraPayload = new byte[extraLength];
        for (var i = 0; i < extraLength; i++) extraPayload[i] = (byte)(0x40 + i);
        var wav = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000, 200), extraChunk: extraPayload);
        var dataOffset = wav.AsSpan().IndexOf("data"u8) + 8;

        var scaled = NotificationSound.ScaleWav(wav, 50);

        Assert.Equal(wav.Length, scaled.Length);
        // заголовок вместе с fmt и лишним чанком (включая pad) не меняется
        Assert.Equal(wav.AsSpan(0, dataOffset).ToArray(), scaled.AsSpan(0, dataOffset).ToArray());
        Assert.Equal((short)500, BinaryPrimitives.ReadInt16LittleEndian(scaled.AsSpan(dataOffset, 2)));
        Assert.Equal((short)-500, BinaryPrimitives.ReadInt16LittleEndian(scaled.AsSpan(dataOffset + 2, 2)));
        Assert.Equal((short)100, BinaryPrimitives.ReadInt16LittleEndian(scaled.AsSpan(dataOffset + 4, 2)));

        // громкость 0 обнуляет только data, не задевая лишний чанк
        var silenced = NotificationSound.ScaleWav(wav, 0);
        Assert.Equal(wav.AsSpan(0, dataOffset).ToArray(), silenced.AsSpan(0, dataOffset).ToArray());
        Assert.All(silenced.AsSpan(dataOffset, 6).ToArray(), b => Assert.Equal(0, b));
    }

    [Fact]
    public void NotificationSound_ScaleWav_DataBeforeFmt_ReturnsCopyUnchanged()
    {
        var wav = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000), dataBeforeFmt: true);

        var scaled = NotificationSound.ScaleWav(wav, 50);

        Assert.Equal(wav, scaled);
        Assert.NotSame(wav, scaled);
    }

    [Theory]
    [InlineData((ushort)3, (ushort)16)] // IEEE float вместо PCM
    [InlineData((ushort)1, (ushort)8)] // PCM, но 8 бит вместо 16
    public void NotificationSound_ScaleWav_UnsupportedFmt_ReturnsCopyUnchanged(ushort format, ushort bitsPerSample)
    {
        var wav = BuildWav(format, bitsPerSample, Samples(1000, -1000));

        var scaled = NotificationSound.ScaleWav(wav, 50);

        Assert.Equal(wav, scaled);
        Assert.NotSame(wav, scaled);
    }

    [Theory]
    [InlineData(100)] // dataSize больше, чем осталось в массиве (обрезанный файл)
    [InlineData(-4)] // отрицательный размер чанка
    public void NotificationSound_ScaleWav_BrokenDataSize_ReturnsCopyUnchanged(int declaredDataSize)
    {
        var wav = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1000, -1000), declaredDataSize: declaredDataSize);

        var scaled = NotificationSound.ScaleWav(wav, 50);

        Assert.Equal(wav, scaled);
        Assert.NotSame(wav, scaled);
    }

    [Fact]
    public void NotificationSound_ScaleWav_RoundsHalfAwayFromZero_NotToEven()
    {
        // При 50% нечётные сэмплы дают половину: 2.5, 0.5, -2.5... — именно здесь AwayFromZero и ToEven расходятся.
        var wav = BuildWav(format: 1, bitsPerSample: 16, data: Samples(1, 5, 7, -1, -5, -7));

        var scaled = NotificationSound.ScaleWav(wav, 50);

        var dataOffset = wav.AsSpan().IndexOf("data"u8) + 8;
        var expected = new short[] { 1, 3, 4, -1, -3, -4 };
        for (var i = 0; i < expected.Length; i++)
        {
            var actual = BinaryPrimitives.ReadInt16LittleEndian(scaled.AsSpan(dataOffset + i * 2, 2));
            Assert.Equal(expected[i], actual);
        }

        // контроль: банковское округление дало бы другое значение для 2.5 (2 вместо 3)
        Assert.Equal(3, (int)Math.Round(5 * 0.5, MidpointRounding.AwayFromZero));
        Assert.Equal(2, (int)Math.Round(5 * 0.5, MidpointRounding.ToEven));
    }

    private static byte[] Samples(params short[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2, 2), values[i]);
        return bytes;
    }

    private static byte[] BuildWav(
        ushort format,
        ushort bitsPerSample,
        byte[] data,
        byte[]? extraChunk = null,
        bool dataBeforeFmt = false,
        int? declaredDataSize = null)
    {
        var fmt = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(0), format);
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(2), 1); // channels
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(4), 8000); // sample rate
        BinaryPrimitives.WriteUInt32LittleEndian(fmt.AsSpan(8), 8000 * 2); // byte rate
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(12), 2); // block align
        BinaryPrimitives.WriteUInt16LittleEndian(fmt.AsSpan(14), bitsPerSample);

        var body = new List<byte>();
        if (!dataBeforeFmt)
        {
            AppendChunk(body, "fmt ", fmt);
            if (extraChunk is not null) AppendChunk(body, "LIST", extraChunk);
            AppendChunk(body, "data", data, declaredDataSize);
        }
        else
        {
            AppendChunk(body, "data", data, declaredDataSize);
            AppendChunk(body, "fmt ", fmt);
        }

        var wav = new byte[12 + body.Count];
        "RIFF"u8.CopyTo(wav);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        "WAVE"u8.CopyTo(wav.AsSpan(8));
        body.CopyTo(wav, 12);
        return wav;
    }

    private static void AppendChunk(List<byte> target, string id, byte[] payload, int? declaredSize = null)
    {
        target.AddRange(System.Text.Encoding.ASCII.GetBytes(id));
        var sizeBytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(sizeBytes, declaredSize ?? payload.Length);
        target.AddRange(sizeBytes);
        target.AddRange(payload);
        // чанки RIFF выровнены по чётной границе: после нечётного payload идёт pad-байт
        if (declaredSize is null && (payload.Length & 1) == 1) target.Add(0);
    }

    [Fact]
    public void NotificationSound_Play_CachesPlayerByVolume_AndRecreatesOnChange()
    {
        NotificationSound.ResetCacheForTests();
        try
        {
            NotificationSound.Play(100);
            var first = NotificationSound.CachedPlayer;
            Assert.NotNull(first);
            Assert.Equal(100, NotificationSound.CachedVolume);

            // та же громкость — тот же плеер и поток, без пересоздания
            NotificationSound.Play(100);
            Assert.Same(first, NotificationSound.CachedPlayer);
            Assert.Equal(100, NotificationSound.CachedVolume);

            // смена громкости — новый плеер из масштабированного MemoryStream
            NotificationSound.Play(50);
            var second = NotificationSound.CachedPlayer;
            Assert.NotNull(second);
            Assert.NotSame(first, second);
            Assert.Equal(50, NotificationSound.CachedVolume);

            // 0 и отрицательная — тишина: плеер не пересоздаётся и не играет
            NotificationSound.Play(0);
            NotificationSound.Play(-5);
            Assert.Same(second, NotificationSound.CachedPlayer);
            Assert.Equal(50, NotificationSound.CachedVolume);
        }
        finally
        {
            NotificationSound.ResetCacheForTests();
        }
    }
}
