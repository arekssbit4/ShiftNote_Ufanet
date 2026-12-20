using System.Buffers.Binary;
using System.Media;
using ShiftNote.UI;

namespace ShiftNote.Client;

internal static class NotificationSound
{
    private const int WavHeaderLength = 44;
    private const int PcmFormat = 1;
    private const int BitsPerSample = 16;

    private static readonly object Gate = new();

    // Кэш плеера по последней громкости: поток и плеер держим живыми, пока они нужны,
    // а при смене громкости пересоздаём из масштабированного WAV и освобождаем старые.
    private static SoundPlayer? _player;
    private static MemoryStream? _stream;
    private static int _playerVolume = -1;

    /// <summary>
    /// Проигрывает встроенный сигнал с громкостью 0..100 (100 — полный уровень ассета, 0 — без звука).
    /// Ошибки звука не критичны для приложения и наружу не выбрасываются.
    /// </summary>
    public static void Play(int volumePercent)
    {
        var volume = SoundVolumePolicy.Clamp(volumePercent);
        if (volume == 0) return;

        try
        {
            lock (Gate)
            {
                var player = GetPlayerLocked(volume);
                if (player is null) return;
                player.Play();
            }
        }
        catch
        {
            // отсутствие аудиоустройства или занятый файл не должны ломать уведомления
        }
    }

    /// <summary>
    /// Масштабирует 16-bit PCM WAV на volumePercent/100 (с округлением и ограничением диапазона short).
    /// Заголовок и прочие чанки копируются без изменений; 100 — исходные байты, 0 — тишина в data-секции.
    /// Значения вне 0..100 клэмпятся. Неподдерживаемый/битый WAV возвращается копией без изменений.
    /// </summary>
    internal static byte[] ScaleWav(byte[] wav, int volumePercent)
    {
        ArgumentNullException.ThrowIfNull(wav);
        var volume = SoundVolumePolicy.Clamp(volumePercent);
        var result = (byte[])wav.Clone();
        if (volume == 100) return result;

        if (!TryFindDataChunk(result, out var dataOffset, out var dataSize))
            return result;

        if (volume == 0)
        {
            Array.Clear(result, dataOffset, dataSize);
            return result;
        }

        for (var offset = dataOffset; offset + 1 < dataOffset + dataSize; offset += 2)
        {
            var sample = BinaryPrimitives.ReadInt16LittleEndian(result.AsSpan(offset, 2));
            var scaled = (int)Math.Round(sample * (volume / 100.0), MidpointRounding.AwayFromZero);
            var clamped = (short)Math.Clamp(scaled, short.MinValue, short.MaxValue);
            BinaryPrimitives.WriteInt16LittleEndian(result.AsSpan(offset, 2), clamped);
        }

        return result;
    }

    internal static int CachedVolume
    {
        get
        {
            lock (Gate)
                return _playerVolume;
        }
    }

    internal static object? CachedPlayer
    {
        get
        {
            lock (Gate)
                return _player;
        }
    }

    internal static void ResetCacheForTests()
    {
        lock (Gate)
        {
            Release(_player, _stream);
            _player = null;
            _stream = null;
            _playerVolume = -1;
        }
    }

    private static SoundPlayer? GetPlayerLocked(int volume)
    {
        if (_player is not null && _playerVolume == volume)
            return _player;

        var wav = EmbeddedAssets.Read(EmbeddedAssets.SoundResourceName);
        if (wav is null || wav.Length <= WavHeaderLength)
            return null;

        try
        {
            var scaled = ScaleWav(wav, volume);
            var stream = new MemoryStream(scaled, writable: false);
            var player = new SoundPlayer(stream);

            var oldPlayer = _player;
            var oldStream = _stream;
            _player = player;
            _stream = stream;
            _playerVolume = volume;
            Release(oldPlayer, oldStream);
            return player;
        }
        catch
        {
            return null;
        }
    }

    private static void Release(SoundPlayer? player, MemoryStream? stream)
    {
        try { player?.Dispose(); } catch { }
        try { stream?.Dispose(); } catch { }
    }

    /// <summary>Ищет чанк data в каноническом RIFF/WAVE с 16-bit PCM (fmt + data).</summary>
    private static bool TryFindDataChunk(byte[] wav, out int dataOffset, out int dataSize)
    {
        dataOffset = 0;
        dataSize = 0;
        if (wav.Length < WavHeaderLength) return false;
        if (wav[0] != 'R' || wav[1] != 'I' || wav[2] != 'F' || wav[3] != 'F') return false;
        if (wav[8] != 'W' || wav[9] != 'A' || wav[10] != 'V' || wav[11] != 'E') return false;

        var formatOk = false;
        var position = 12;
        while (position + 8 <= wav.Length)
        {
            var id = wav.AsSpan(position, 4);
            var size = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(position + 4, 4));
            if (size < 0) return false;

            var payload = position + 8;
            if (size > wav.Length - payload) return false;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16) return false;
                var format = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payload, 2));
                var bits = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(payload + 14, 2));
                formatOk = format == PcmFormat && bits == BitsPerSample;
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!formatOk) return false;
                dataOffset = payload;
                dataSize = size - size % 2; // неполный сэмпл в конце не масштабируем
                return dataSize > 0;
            }

            // чанки выровнены по чётной границе (pad byte)
            position = payload + size + (size & 1);
        }

        return false;
    }
}
