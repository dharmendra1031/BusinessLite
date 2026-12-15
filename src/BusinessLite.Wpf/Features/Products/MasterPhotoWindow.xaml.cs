using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BusinessLite.Core.Products;
using BusinessLite.Core.Setup;
using Microsoft.Win32;

namespace BusinessLite.Wpf;

internal sealed partial class MasterPhotoWindow : Window
{
    private readonly DevelopmentWorkspace workspace;
    private readonly OwnerBusinessPreview scope;
    private readonly MasterImageKind kind;
    private readonly long targetId;
    private byte[]? draft;
    private bool dirty, busy, loaded;
    internal bool Changed { get; private set; }
    internal bool AccessDenied { get; private set; }

    internal MasterPhotoWindow(DevelopmentWorkspace workspace, OwnerBusinessPreview scope,
        MasterImageKind kind, long id, string title)
    {
        this.workspace = workspace;
        this.scope = scope;
        this.kind = kind;
        targetId = id;
        InitializeComponent();
        heading.Text = title;
        SetBusy(true);
        Loaded += async (_, _) => await ReadAsync();
        Closing += (_, e) => { if (busy) e.Cancel = true; };
    }

    private void SetBusy(bool value)
    {
        busy = value;
        chooseButton.IsEnabled = !value && loaded;
        removeButton.IsEnabled = !value && loaded && draft is not null;
        saveButton.IsEnabled = !value && loaded && dirty;
        closeButton.IsEnabled = !value;
    }

    private async Task ReadAsync()
    {
        SetBusy(true);
        try
        {
            var result = await workspace.ReadMasterImageAsync(scope, kind, targetId);
            if (!result.Succeeded)
            {
                AccessDenied = result.Error == ProductOperationError.AccessDenied;
                status.Text = result.Message ?? "Photo unavailable.";
                return;
            }
            draft = result.Value;
            loaded = true;
            ShowDraft();
        }
        finally
        {
            SetBusy(false);
            if (AccessDenied) Close();
        }
    }

    private void ShowDraft()
    {
        preview.Source = null;
        placeholder.Visibility = Visibility.Visible;
        if (draft is null) return;
        try
        {
            using var stream = new MemoryStream(draft, writable: false);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();
            preview.Source = image;
            placeholder.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or FormatException)
        {
            status.Text = ShopUi.Text("Photo cannot be displayed. Choose a replacement.", "फोटो नहीं दिख रही। दूसरी फोटो चुनें।");
        }
    }

    private void ChooseClick(object sender, RoutedEventArgs e)
    {
        if (busy || !loaded) return;
        var picker = new OpenFileDialog { Filter = "Images (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png", CheckFileExists = true, Multiselect = false };
        if (picker.ShowDialog(this) != true) return;
        try
        {
            draft = Normalize(picker.FileName);
            dirty = true;
            status.Text = ShopUi.Text("Preview. Save to apply.", "फोटो देखें और सेव करें।");
            ShowDraft();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or ArgumentException or UnauthorizedAccessException or FormatException)
        {
            status.Text = ShopUi.Text("Choose a valid JPG or PNG, up to 8 MB and 4096 pixels.", "सही JPG या PNG चुनें: अधिकतम 8 MB और 4096 पिक्सेल।");
        }
        finally { SetBusy(false); }
    }

    private static byte[] Normalize(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is < 1 or > 8 * 1024 * 1024) throw new ArgumentException("Unsupported image size.");
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
        if (decoder is not (PngBitmapDecoder or JpegBitmapDecoder) || decoder.Frames.Count != 1)
            throw new ArgumentException("Use a single JPG or PNG image.");
        var frame = decoder.Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if (width is < 1 or > 4096 || height is < 1 or > 4096) throw new ArgumentException("Unsupported image dimensions.");
        double scale = Math.Min(1d, 256d / Math.Max(width, height));
        BitmapSource resized = scale < 1 ? new TransformedBitmap(frame, new ScaleTransform(scale, scale)) : frame;
        var normalized = new FormatConvertedBitmap(resized, PixelFormats.Bgra32, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(normalized));
        using var output = new MemoryStream();
        encoder.Save(output);
        if (output.Length > 300000) throw new ArgumentException("Normalized photo exceeds supported size.");
        return output.ToArray();
    }

    private void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (busy || !loaded || draft is null) return;
        draft = null;
        dirty = true;
        ShowDraft();
        status.Text = ShopUi.Text("Save to remove this photo.", "फोटो हटाने के लिए सेव करें।");
        SetBusy(false);
    }

    private async void SaveClick(object sender, RoutedEventArgs e)
    {
        if (busy || !loaded || !dirty) return;
        SetBusy(true);
        try
        {
            var result = await workspace.SaveMasterImageAsync(scope, kind, targetId, draft);
            if (!result.Succeeded)
            {
                AccessDenied = result.Error == ProductOperationError.AccessDenied;
                status.Text = result.Message ?? "Photo could not be saved.";
                return;
            }
            Changed = true;
            dirty = false;
            status.Text = ShopUi.Text("Photo saved.", "फोटो सेव हो गई।");
        }
        finally
        {
            SetBusy(false);
            if (AccessDenied) Close();
        }
    }

    private void CloseClick(object sender, RoutedEventArgs e) { if (!busy) Close(); }
}
