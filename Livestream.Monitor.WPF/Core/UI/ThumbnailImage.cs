using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Livestream.Monitor.Model;

namespace Livestream.Monitor.WPF.Core.UI;

/// <summary>
/// Shows a preview picture in an <see cref="Image"/> decoded at the size it is displayed at, instead of at its full
/// size. The compressed picture comes from <see cref="ThumbnailCache.Shared"/>; only the visible tile holds decoded
/// pixels. After the tile is resized, the picture is decoded again once resizing has stopped.
/// </summary>
/// <remarks>
/// The image's parent decides the size, because an image without a picture has no size of its own. The image should
/// use <see cref="Stretch.UniformToFill"/> so the decoded picture, which covers the tile, is centered and cropped.
/// </remarks>
public static class ThumbnailImage
{
    private static readonly TimeSpan ResizeDelay = TimeSpan.FromMilliseconds(300);

    public static readonly DependencyProperty UrlProperty = DependencyProperty.RegisterAttached(
        "Url", typeof(string), typeof(ThumbnailImage), new PropertyMetadata(null, OnUrlChanged));

    private static readonly DependencyProperty LoaderProperty = DependencyProperty.RegisterAttached(
        "Loader", typeof(Loader), typeof(ThumbnailImage));

    public static string GetUrl(Image image) => (string)image.GetValue(UrlProperty);

    public static void SetUrl(Image image, string value) => image.SetValue(UrlProperty, value);

    /// <summary>
    /// The smallest whole-pixel size with the picture's aspect ratio that covers the target. The part that sticks out
    /// is cropped when shown.
    /// </summary>
    public static (int Width, int Height) CoverSize(int sourceWidth, int sourceHeight, int targetWidth, int targetHeight)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || targetWidth <= 0 || targetHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(sourceWidth), "All sizes must be positive.");

        var scale = Math.Max((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
        // Round to 6 decimals first, so a product like 359.99999999 does not round up to an extra pixel.
        var width = Math.Max(targetWidth, (int)Math.Ceiling(Math.Round(sourceWidth * scale, 6)));
        var height = Math.Max(targetHeight, (int)Math.Ceiling(Math.Round(sourceHeight * scale, 6)));
        return (width, height);
    }

    private static void OnUrlChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Image image) return;

        var loader = (Loader)image.GetValue(LoaderProperty);
        if (loader == null)
        {
            loader = new Loader(image);
            image.SetValue(LoaderProperty, loader);
        }

        loader.UrlChanged();
    }

    private sealed class Loader
    {
        private readonly Image image;
        private readonly DispatcherTimer resizeTimer;
        private FrameworkElement parent;
        private int request;
        private string shownUrl;
        private (int Width, int Height) shownSize;

        public Loader(Image image)
        {
            this.image = image;
            MemoryTelemetry.Track(image, "tileImages"); // TEMPORARY memory diagnostics.
            resizeTimer = new DispatcherTimer(DispatcherPriority.Background, image.Dispatcher) { Interval = ResizeDelay };
            resizeTimer.Tick += (_, _) =>
            {
                resizeTimer.Stop();
                _ = LoadAsync();
            };
            image.Loaded += (_, _) => Attach();
            image.Unloaded += (_, _) => Detach();
            if (image.IsLoaded) Attach();
        }

        public void UrlChanged()
        {
            // Keep the old picture until the new one is ready, so a refreshed preview does not flicker.
            if (string.IsNullOrWhiteSpace(GetUrl(image)))
            {
                request++;
                image.Source = null;
                shownUrl = null;
                return;
            }

            _ = LoadAsync();
        }

        private void Attach()
        {
            Detach();
            parent = VisualTreeHelper.GetParent(image) as FrameworkElement;
            if (parent != null) parent.SizeChanged += OnParentSizeChanged;
            _ = LoadAsync();
        }

        private void Detach()
        {
            resizeTimer.Stop();
            if (parent != null) parent.SizeChanged -= OnParentSizeChanged;
            parent = null;
        }

        private void OnParentSizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Show the current picture scaled meanwhile and decode again once resizing has stopped.
            if (image.Source == null)
            {
                _ = LoadAsync();
                return;
            }

            resizeTimer.Stop();
            resizeTimer.Start();
        }

        private async Task LoadAsync()
        {
            var url = GetUrl(image);
            if (parent == null || string.IsNullOrWhiteSpace(url)) return;

            var target = TargetSize();
            if (target.Width <= 0 || target.Height <= 0) return;
            if (url == shownUrl && target == shownSize && image.Source != null) return;

            var current = ++request;
            try
            {
                var bytes = await ThumbnailCache.Shared.GetAsync(url);
                if (current != request) return;

                var bitmap = await Task.Run(() => Decode(bytes, target));
                if (current != request) return;

                image.Source = bitmap;
                shownUrl = url;
                shownSize = target;
            }
            catch (Exception)
            {
                // A missing or broken picture leaves the tile's background; the next load tries again.
            }
        }

        private (int Width, int Height) TargetSize()
        {
            var dpi = VisualTreeHelper.GetDpi(image);
            return ((int)Math.Ceiling(Math.Round(parent.ActualWidth * dpi.DpiScaleX, 3)),
                    (int)Math.Ceiling(Math.Round(parent.ActualHeight * dpi.DpiScaleY, 3)));
        }
    }

    private static BitmapSource Decode(byte[] bytes, (int Width, int Height) target)
    {
        int sourceWidth, sourceHeight;
        using (var header = new MemoryStream(bytes, writable: false))
        {
            // Reads only the header for the picture size.
            var frame = BitmapDecoder.Create(header, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            sourceWidth = frame.PixelWidth;
            sourceHeight = frame.PixelHeight;
        }

        var size = CoverSize(sourceWidth, sourceHeight, target.Width, target.Height);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.StreamSource = new MemoryStream(bytes, writable: false);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        bitmap.DecodePixelWidth = size.Width;
        bitmap.DecodePixelHeight = size.Height;
        bitmap.EndInit();
        bitmap.Freeze();
        MemoryTelemetry.Track(bitmap, "decodedPictures"); // TEMPORARY memory diagnostics.
        MemoryTelemetry.CountDecode(bitmap.PixelWidth, bitmap.PixelHeight);
        return bitmap;
    }
}
