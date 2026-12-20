using System.Drawing;

namespace ShiftNote.Client;

internal static class AppIcon
{
    private static readonly byte[]? Bytes = EmbeddedAssets.Read(EmbeddedAssets.IconResourceName);

    public static Icon? Load(int size)
    {
        if (Bytes is null)
            return null;

        try
        {
            return new Icon(new MemoryStream(Bytes), new Size(size, size));
        }
        catch
        {
            return null;
        }
    }
}
