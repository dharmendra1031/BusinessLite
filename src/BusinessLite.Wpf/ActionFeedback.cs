using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace BusinessLite.Wpf;

internal sealed partial class SetupWindow
{
    private bool actionBusy;
    private Task pendingProductAction=Task.CompletedTask;
    private string lastOutcome="";
    private object? normalActionContent;

    private void BeginAction(Button button,string label,bool processing)
    {
        if(actionBusy) throw new InvalidOperationException("An action is already running.");
        actionBusy=true;normalActionContent=button.Content;
        button.Content=label;button.Background=processing?new SolidColorBrush(Color.FromRgb(37,99,235)):Muted;
        status.Text=processing?"Processing — please wait.":"Loading products…";
        Cursor=System.Windows.Input.Cursors.Wait;shell.IsEnabled=false;
    }
    private void EndAction(Button button)
    {
        shell.IsEnabled=true;Cursor=null;
        button.Content=normalActionContent;button.Background=Teal.Clone();actionBusy=false;
    }
    private void SetOutcomeButton(Button button,bool success)
    {
        button.Content=success?"✓ Saved":"Retry";
        button.Background=new SolidColorBrush(success?Color.FromRgb(21,128,61):Color.FromRgb(185,28,28));
    }
    private void ResetOutcomeButton(Button button)
    {button.Content=normalActionContent;button.Background=Teal.Clone();}

    private void ShowOutcome(bool success,string title,string message)
    {
        lastOutcome=success?"success":"failure";
        var accent=new SolidColorBrush(success?Color.FromRgb(21,128,61):Color.FromRgb(185,28,28));
        var dialog=new Window {Title=title,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=420,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,Background=Brushes.White,FontFamily=FontFamily,FontSize=14};
        var panel=new StackPanel {Margin=new Thickness(24)};
        panel.Children.Add(Copy(success?"✓":"!",32,accent,true));
        var heading=Copy(title,22,Ink,true);heading.Margin=new Thickness(0,5,0,8);panel.Children.Add(heading);
        var bodyText=Copy(message,14,Muted);bodyText.Margin=new Thickness(0,0,0,18);panel.Children.Add(bodyText);
        var ok=new Button {Content="OK",IsDefault=true,IsCancel=true,Background=accent,Foreground=Brushes.White,
            BorderThickness=new Thickness(0),MinHeight=38,Width=110,HorizontalAlignment=HorizontalAlignment.Right};
        ok.Click+=(_,_)=>dialog.Close();panel.Children.Add(ok);dialog.Content=panel;
        if(!uiTest && SystemParameters.MenuAnimation)
            panel.BeginAnimation(OpacityProperty,new System.Windows.Media.Animation.DoubleAnimation(0.8,1,TimeSpan.FromMilliseconds(180))
                {FillBehavior=System.Windows.Media.Animation.FillBehavior.Stop});
        if(uiTest) dialog.Loaded+=(_,_)=>dialog.Dispatcher.BeginInvoke(new Action(()=>{
            string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
            if(!string.IsNullOrEmpty(output))
            {
                var file=Path.Combine(output,success?"12-popup-success.png":"13-popup-failure.png");
                if(!File.Exists(file))
                {
                    panel.UpdateLayout();var dpi=VisualTreeHelper.GetDpi(panel);
                    var bitmap=new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth*dpi.DpiScaleX),
                        (int)Math.Ceiling(panel.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,PixelFormats.Pbgra32);
                    bitmap.Render(panel);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));
                    using var stream=File.Create(file);encoder.Save(stream);
                }
            }
            dialog.Close();
        }));
        dialog.ShowDialog();
    }
}
