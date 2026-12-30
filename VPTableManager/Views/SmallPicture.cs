using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;

namespace VPTableManager.Views;

/// <summary>
/// Attached property <c>SmallPicture.File</c>: a picture file on this PC, read in the background and kept small.
/// Achievements use it: a list of 165 shares about 30 pictures.
/// </summary>
public sealed class SmallPicture : AvaloniaObject
{
    const int Width = 96;
    const int KeepInMemory = 100;

    public static readonly AttachedProperty<string?> FileProperty =
        AvaloniaProperty.RegisterAttached<SmallPicture, Image, string?>("File");

    public static string? GetFile(Image img) => img.GetValue(FileProperty);

    public static void SetFile(Image img, string? value) => img.SetValue(FileProperty, value);

    // Only used on the UI thread.
    static readonly Dictionary<string, Task<Bitmap?>> Memory = [];

    static SmallPicture() =>
        FileProperty.Changed.AddClassHandler<Image>(
            async (img, e) =>
            {
                img.Source = null;
                if (e.NewValue is not string file || file == "")
                {
                    return;
                }
                if (!Memory.TryGetValue(file, out var load))
                {
                    if (Memory.Count >= KeepInMemory)
                    {
                        Memory.Clear(); // pictures on show stay until their window closes
                    }
                    Memory[file] = load = Task.Run(() => Read(file));
                }
                var picture = await load;
                if (GetFile(img) == file)
                {
                    img.Source = picture;
                }
            }
        );

    static Bitmap? Read(string file)
    {
        try
        {
            using var s = File.OpenRead(file);
            return Bitmap.DecodeToWidth(s, Width);
        }
        catch (Exception)
        {
            return null; // the row is shown without it
        }
    }
}
