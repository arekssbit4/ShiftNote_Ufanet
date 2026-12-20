namespace ShiftNote.Client;

internal static class EmbeddedAssets
{
    internal const string IconResourceName = "ShiftNote.Client.Assets.shiftnote.ico";
    internal const string SoundResourceName = "ShiftNote.Client.Assets.notify.wav";

    public static byte[]? Read(string resourceName)
    {
        try
        {
            using var stream = typeof(EmbeddedAssets).Assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
                return null;

            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            return copy.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
