using Clippings.App.Views;
using Clippings.Core.Editing;
using SkiaSharp;

namespace Clippings.App.Services;

public sealed class PinnedImageService
{
    private readonly List<PinnedImageWindow> _windows = [];

    public int Count => _windows.Count;

    public void Pin(SKBitmap bitmap, PixelRect? physicalAnchor = null)
    {
        ArgumentNullException.ThrowIfNull(bitmap);

        var window = new PinnedImageWindow(bitmap, physicalAnchor, CloseAll);
        _windows.Add(window);
        window.Closed += (_, _) => _windows.Remove(window);
        window.Show();
    }

    public void CloseAll()
    {
        foreach (var window in _windows.ToList())
        {
            try
            {
                window.Close();
            }
            catch (InvalidOperationException)
            {
                // 視窗已關閉時忽略
            }
        }

        _windows.Clear();
    }
}
