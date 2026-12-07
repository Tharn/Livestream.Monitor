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

/// <summary>What <see cref="ThumbnailImage"/> has to show in an image.</summary>
public enum ThumbnailStatus
{
    Unavailable,
    Loading,
    Loaded,
}

/// <summary>
/// Shows a preview picture in an <see cref="Image"/> decoded at the size it is displayed at, instead of at its full
/// size. The compressed picture comes from <see cref="ThumbnailCache.Shared"/>; only the visible tile holds decoded
/// pixels. After the tile is resized, the picture is decoded again once resizing has stopped. When the address changes,
/// the current picture stays until the new one is decoded, so the tile switches pictures without showing its background.
/// An image reused for different streams sets ClearOnChange instead, so it never shows another stream's picture.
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

    /// <summary>
    /// Drops the picture as soon as the address changes, and does not make the new address wait for the old one's
    /// download. Set it before the address.
    /// </summary>
    public static readonly DependencyProperty ClearOnChangeProperty = DependencyProperty.RegisterAttached(
        "ClearOnChange", typeof(bool), typeof(ThumbnailImage), new PropertyMetadata(false));

    public static readonly DependencyProperty StatusProperty = DependencyProperty.RegisterAttached(
        "Status", typeof(ThumbnailStatus), typeof(ThumbnailImage), new PropertyMetadata(ThumbnailStatus.Unavailable));

    private static readonly DependencyProperty LoaderProperty = DependencyProperty.RegisterAttached(
        "Loader", typeof(Loader), typeof(ThumbnailImage));

    public static string GetUrl(Image image) => (string)image.GetValue(UrlProperty);

    public static void SetUrl(Image image, string value) => image.SetValue(UrlProperty, value);

    public static bool GetClearOnChange(Image image) => (bool)image.GetValue(ClearOnChangeProperty);

    public static void SetClearOnChange(Image image, bool value) => image.SetValue(ClearOnChangeProperty, value);

    public static ThumbnailStatus GetStatus(Image image) => (ThumbnailStatus)image.GetValue(StatusProperty);

    public static void SetStatus(Image image, ThumbnailStatus value) => image.SetValue(StatusProperty, value);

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

    /// <summary>
    /// Keeps one tile's picture in line with what the tile wants. Events only record that something changed and queue
    /// one update pass; the pass is the only place that starts work, and at most one load runs per tile (with
    /// ClearOnChange, one per address).
    /// </summary>
    private sealed class Loader
    {
        private readonly Image image;
        private readonly DispatcherTimer settleTimer;
        private FrameworkElement parent;
        private bool passQueued;
        private DateTime lastSizeChange;
        private (string Url, int Width, int Height)? shown;
        private (string Url, int Width, int Height)? loading;
        private (string Url, int Width, int Height)? failed;

        public Loader(Image image)
        {
            this.image = image;
            settleTimer = new DispatcherTimer(DispatcherPriority.Background, image.Dispatcher);
            settleTimer.Tick += (_, _) =>
            {
                settleTimer.Stop();
                RequestPass();
            };
            image.Loaded += (_, _) => Attach();
            image.Unloaded += (_, _) => Detach();
            if (image.IsLoaded) Attach();
        }

        public void UrlChanged()
        {
            if (GetClearOnChange(image))
            {
                // Cleared here, not in the pass, which runs only after the image has been drawn.
                image.Source = null;
                shown = null;
                failed = null;
                SetStatus(image, string.IsNullOrWhiteSpace(GetUrl(image)) ? ThumbnailStatus.Unavailable : ThumbnailStatus.Loading);
            }

            RequestPass();
        }

        private void Attach()
        {
            Detach();
            parent = VisualTreeHelper.GetParent(image) as FrameworkElement;
            if (parent != null) parent.SizeChanged += OnParentSizeChanged;
            failed = null; // A tile shown again tries a failed picture again.
            RequestPass();
        }

        private void Detach()
        {
            settleTimer.Stop();
            if (parent != null) parent.SizeChanged -= OnParentSizeChanged;
            parent = null;
        }

        private void OnParentSizeChanged(object sender, SizeChangedEventArgs e)
        {
            lastSizeChange = DateTime.UtcNow;
            RequestPass();
        }

        /// <summary>Queues one update pass. Changes arriving before it runs are handled by that same pass.</summary>
        private void RequestPass()
        {
            if (passQueued) return;

            passQueued = true;
            // ContextIdle runs after layout and rendering, so the tile has its final size by then.
            image.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(Pass));
        }

        private (string Url, int Width, int Height)? Wanted()
        {
            var url = GetUrl(image);
            if (parent == null || string.IsNullOrWhiteSpace(url)) return null;

            var dpi = VisualTreeHelper.GetDpi(image);
            var width = (int)Math.Ceiling(Math.Round(parent.ActualWidth * dpi.DpiScaleX, 3));
            var height = (int)Math.Ceiling(Math.Round(parent.ActualHeight * dpi.DpiScaleY, 3));
            return width > 0 && height > 0 ? (url, width, height) : null;
        }

        private void Pass()
        {
            passQueued = false;

            if (string.IsNullOrWhiteSpace(GetUrl(image)))
            {
                image.Source = null;
                shown = null;
                SetStatus(image, ThumbnailStatus.Unavailable);
                return;
            }

            var wanted = Wanted();
            if (wanted == null || wanted == shown || wanted == failed) return;

            // One load at a time. When it ends, it queues another pass, which handles whatever is wanted by then.
            if (loading != null && (!GetClearOnChange(image) || loading.Value.Url == wanted.Value.Url)) return;

            // Only the size changed: keep the scaled picture until the size has been stable for a moment.
            if (shown?.Url == wanted.Value.Url && image.Source != null)
            {
                var wait = ResizeDelay - (DateTime.UtcNow - lastSizeChange);
                if (wait > TimeSpan.Zero)
                {
                    settleTimer.Stop();
                    settleTimer.Interval = wait;
                    settleTimer.Start();
                    return;
                }
            }

            _ = LoadAsync(wanted.Value);
        }

        private async Task LoadAsync((string Url, int Width, int Height) key)
        {
            loading = key;
            if (image.Source == null) SetStatus(image, ThumbnailStatus.Loading);
            try
            {
                var bytes = await ThumbnailCache.Shared.GetAsync(key.Url);
                if (Wanted() != key) return; // Superseded while downloading: skip the decode.

                var bitmap = await Task.Run(() => Decode(bytes, (key.Width, key.Height)));
                if (Wanted() != key) return;

                image.Source = bitmap;
                shown = key;
                SetStatus(image, ThumbnailStatus.Loaded);
            }
            catch (Exception)
            {
                // A missing or broken picture leaves the tile's background until the tile is shown again. A tile that
                // now shows another stream drops the old stream's picture rather than keep showing it.
                failed = key;
                if (shown != null && shown.Value.Url != key.Url && Wanted() == key)
                {
                    image.Source = null;
                    shown = null;
                }

                if (image.Source == null && Wanted() == key) SetStatus(image, ThumbnailStatus.Unavailable);
            }
            finally
            {
                if (loading == key) loading = null;
                RequestPass();
            }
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
        return bitmap;
    }
}
