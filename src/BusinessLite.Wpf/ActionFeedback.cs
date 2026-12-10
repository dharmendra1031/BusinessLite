using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BusinessLite.Wpf;

// Owns native operation feedback, without depending on a specific setup window.
internal sealed class ActionFeedback
{
    private readonly Window owner;
    private readonly Grid shell;
    private readonly TextBlock status;
    private readonly bool uiTest;
    private static Brush Ink => ThemePalette.Get("Ink");
    private static Brush Muted => ThemePalette.Get("Muted");
    private static Brush Teal => ThemePalette.Get("Primary");

    private readonly Grid feedbackRoot;
    private readonly Border busyCard;
    private readonly TextBlock busyTitle;
    private readonly TextBlock busyDetail;
    private readonly ProgressBar busyProgress;
    internal bool IsBusy { get; private set; }
    internal string LastOutcome { get; private set; } = "";

    internal ActionFeedback(Window owner, Grid shell, Grid feedbackRoot, Border busyCard,
        TextBlock busyTitle, TextBlock busyDetail, ProgressBar busyProgress, TextBlock status, bool test)
    {
        this.owner = owner;
        this.shell = shell;
        this.feedbackRoot = feedbackRoot;
        this.busyCard = busyCard;
        this.busyTitle = busyTitle;
        this.busyDetail = busyDetail;
        this.busyProgress = busyProgress;
        this.status = status;
        uiTest = test;
    }

    private static TextBlock Copy(string text, double size, Brush color, bool bold = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            Foreground = color,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap
        };

    private void ShowBusyCard(bool processing)
    {
        busyTitle.Text = processing ? "Saving product…" : "Loading products…";
        busyDetail.Text = processing ? "Please wait while your changes are saved." : "Retrieving products from your local catalogue.";
        busyProgress.IsIndeterminate = !uiTest && SystemParameters.MenuAnimation;
        busyCard.Visibility = Visibility.Visible;
    }
    private object? normalActionContent;

    internal void BeginAction(Button button, string label, bool processing)
    {
        if (IsBusy) throw new InvalidOperationException("An action is already running.");
        IsBusy = true;
        normalActionContent = button.Content;
        button.Content = label;
        button.Background = processing ? new SolidColorBrush(Color.FromRgb(37, 99, 235)) : Muted;
        status.Text = processing ? "Processing — please wait." : "Loading products…";
        owner.Cursor = System.Windows.Input.Cursors.Wait;
        shell.IsEnabled = false;
        ShowBusyCard(processing);
#if BUSINESSLITE_UI_SMOKE
        if(uiTest)
        {
            try { CaptureBusy(button,label,processing); }
            catch { EndAction(button);throw; }
        }
#endif
    }
#if BUSINESSLITE_UI_SMOKE
    private void CaptureBusy(Button button,string label,bool processing)
    {
        if(!IsBusy || shell.IsEnabled || button.IsEnabled || !Equals(button.Content,label) ||
            !status.Text.Contains(processing?"Processing":"Loading"))
            throw new Exception("Busy action state was not applied.");
        string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if(string.IsNullOrEmpty(output)) return;
        string file=Path.Combine(output,processing?"14-state-processing.png":"15-state-loading.png");
        if(File.Exists(file)) return;
        owner.UpdateLayout();
        var bounds=button.TransformToAncestor(shell).TransformBounds(new Rect(0,0,button.ActualWidth,button.ActualHeight));
        if(!new Rect(0,0,shell.ActualWidth,shell.ActualHeight).Contains(bounds) || bounds.Width<=0 || bounds.Height<=0)
            throw new Exception("Busy action button outside viewport.");
        var cardBounds=busyCard.TransformToAncestor(feedbackRoot).TransformBounds(new Rect(0,0,busyCard.ActualWidth,busyCard.ActualHeight));
        if(!busyCard.IsVisible || !busyCard.IsEnabled || !busyTitle.IsEnabled ||
            !new Rect(0,0,feedbackRoot.ActualWidth,feedbackRoot.ActualHeight).Contains(cardBounds) || cardBounds.Width<=0 || cardBounds.Height<=0)
            throw new Exception("Readable busy card is missing or clipped.");
        CaptureVisual(feedbackRoot,file);
    }

    private static RenderTargetBitmap CaptureVisual(FrameworkElement root,string file)
    {
        root.UpdateLayout();
        var dpi=VisualTreeHelper.GetDpi(root);
        var bitmap=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth*dpi.DpiScaleX),
            (int)Math.Ceiling(root.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
        bitmap.Render(root);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream=File.Create(file);encoder.Save(stream);
        return bitmap;
    }

#endif

    internal void EndAction(Button button)
    {
        busyProgress.IsIndeterminate = false;
        busyCard.Visibility = Visibility.Collapsed;
        shell.IsEnabled = true;
        owner.Cursor = null;
        button.Content = normalActionContent;
        button.Background = Teal.Clone();
        IsBusy = false;
    }
    internal void SetOutcomeButton(Button button, bool success)
    {
        button.Content = success ? "✓ Saved" : "Retry";
        button.Background = ThemePalette.Get(success ? "SuccessText" : "ErrorText");
    }
    internal void ResetOutcomeButton(Button button)
    { button.Content = normalActionContent; button.Background = Teal.Clone(); }

    // Keep the screen-specific busy state and restore it even when an unexpected error escapes.
    internal static async Task RunWorkspaceActionAsync(Func<Task> action, Action<string> reportError, Action finish)
    {
        try { await action(); }
        catch (ArgumentException ex) { reportError(ex.Message); }
        catch (InvalidOperationException ex) { reportError(ex.Message); }
        finally { finish(); }
    }

    // One native layout for outcomes, warnings and explicit confirmations.
    private static (Window Dialog, Border Root, StackPanel Panel, Button Primary) BuildDialog(
        Window owner, string title, string message, string symbol, Brush accent, bool confirmation)
    {
        var dialog = new Window
        {
            Title = title,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Width = Math.Min(440, SystemParameters.WorkArea.Width),
            MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 24),
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = Brushes.White,
            FontFamily = owner.FontFamily,
            FontSize = 14
        };
        var panel = new StackPanel();
        var root = new Border { Background = Brushes.White, Padding = new Thickness(24), Child = panel };
        panel.Children.Add(Copy(symbol, 32, accent, true));
        var heading = Copy(title, 22, Ink, true);
        heading.Margin = new Thickness(0, 5, 0, 8);
        panel.Children.Add(heading);
        var bodyText = Copy(message, 14, Muted);
        bodyText.Margin = new Thickness(0, 0, 0, 18);
        panel.Children.Add(bodyText);
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        if (confirmation)
        {
            var cancel = new Button
            {
                Content = "Cancel",
                IsCancel = true,
                IsDefault = true,
                MinHeight = 38,
                MinWidth = 100,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(12, 6, 12, 6)
            };
            cancel.Click += (_, _) => dialog.DialogResult = false;
            actions.Children.Add(cancel);
            dialog.Loaded += (_, _) => cancel.Focus();
        }
        var ok = new Button
        {
            Content = confirmation ? "Confirm" : "OK",
            IsDefault = !confirmation,
            IsCancel = !confirmation,
            Background = accent,
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            MinHeight = 38,
            MinWidth = 110,
            Padding = new Thickness(12, 6, 12, 6)
        };
        ok.Click += (_, _) =>
        {
            if (confirmation) dialog.DialogResult = true;
            else dialog.Close();
        };
        actions.Children.Add(ok);
        panel.Children.Add(actions);
        dialog.Content = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = root
        };
        return (dialog, root, panel, ok);
    }

    internal static bool Confirm(Window owner, string message, string title)
    {
        var (dialog, _, _, _) = BuildDialog(owner, title, message, "?", Teal, true);
        return dialog.ShowDialog() == true;
    }

    internal static void Notify(Window owner, string message, string title, bool success)
    {
        var (dialog, _, _, _) = BuildDialog(owner, title, message, success ? "✓" : "!",
            ThemePalette.Get(success ? "SuccessText" : "WarningText"), false);
        dialog.ShowDialog();
    }

    internal void ShowOutcome(bool success, string title, string message)
    {
        LastOutcome = success ? "success" : "failure";
        var accent = (SolidColorBrush)ThemePalette.Get(success ? "SuccessText" : "ErrorText");
        var (dialog, root, panel, ok) = BuildDialog(owner, title, message, success ? "✓" : "!", accent, false);
        if (!uiTest && SystemParameters.MenuAnimation)
            panel.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0.8, 1, TimeSpan.FromMilliseconds(180))
            { FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop });
#if BUSINESSLITE_UI_SMOKE
        Exception? captureError=null;
        if(uiTest) dialog.Loaded+=(_,_)=>dialog.Dispatcher.BeginInvoke(new Action(()=>{
            try
            {
            string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
            if(!string.IsNullOrEmpty(output))
            {
                var file=Path.Combine(output,success?"12-popup-success.png":"13-popup-failure.png");
                if(!File.Exists(file))
                {
                    dialog.UpdateLayout();
                    var bitmap=CaptureVisual(root,file);
                    var bounds=ok.TransformToAncestor(root).TransformBounds(new Rect(0,0,ok.ActualWidth,ok.ActualHeight));
                    if(!new Rect(0,0,root.ActualWidth,root.ActualHeight).Contains(bounds) || bounds.Width<=0 || bounds.Height<=0)
                        throw new Exception("Outcome button clipped.");
                    // Verify actual background and button paint, not only element bounds.
                    int stride=checked(bitmap.PixelWidth*4);
                    var pixels=new byte[checked(stride*bitmap.PixelHeight)];
                    bitmap.CopyPixels(pixels,stride,0);
                    int opaqueWhite=0,accentPixels=0,total=pixels.Length/4;
                    var c=accent.Color;
                    for(int index=0;index<pixels.Length;index+=4)
                    {
                        if(pixels[index+3]==255 && pixels[index]>=248 && pixels[index+1]>=248 && pixels[index+2]>=248) opaqueWhite++;
                        if(pixels[index+3]==255 && Math.Abs(pixels[index]-c.B)<=8 &&
                           Math.Abs(pixels[index+1]-c.G)<=8 && Math.Abs(pixels[index+2]-c.R)<=8) accentPixels++;
                    }
                    if(opaqueWhite<total/4 || accentPixels<total/200)
                        throw new Exception("Outcome capture background or accent failed.");
                }
            }
            }
            catch(Exception ex) {captureError=ex;}
            finally {dialog.Close();}
        }));
#endif
        dialog.ShowDialog();
#if BUSINESSLITE_UI_SMOKE
        if(captureError is not null) throw new InvalidOperationException("Outcome capture failed.",captureError);
#endif
    }
}
