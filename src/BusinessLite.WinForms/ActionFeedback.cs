using System.Drawing.Imaging;

namespace BusinessLite.WinForms;

// Owns native operation feedback, without depending on a specific setup window.
internal sealed class ActionFeedback
{
    private readonly Form owner;
    private readonly Control shell;
    private readonly Label status;
    private readonly Control contentHost;
    private readonly Control footer;
    private readonly bool test;
    private static Color Ink => ThemePalette.Ink;
    private static Color Muted => ThemePalette.Muted;
    private static Color Teal => ThemePalette.Primary;

    private readonly Panel feedbackRoot = new() { Dock = DockStyle.Fill };
    private readonly Panel busyCard = new() { BackColor = Color.White, BorderStyle = BorderStyle.FixedSingle, Visible = false };
    private readonly Label busyTitle = new() { AutoSize = false, Font = new Font("Segoe UI", 15, FontStyle.Bold), ForeColor = Ink };
    private readonly Label busyDetail = new() { AutoSize = false, ForeColor = Muted };
    private readonly ProgressBar busyProgress = new() { Style = ProgressBarStyle.Marquee, MarqueeAnimationSpeed = 0 };
    internal bool IsBusy { get; private set; }
    internal string LastOutcome { get; private set; } = "";

    internal ActionFeedback(Form owner, Control shell, Label status,
        Control contentHost, Control footer, bool test)
    {
        this.owner = owner;
        this.shell = shell;
        this.status = status;
        this.contentHost = contentHost;
        this.footer = footer;
        this.test = test;
        InstallBusyCard();
    }

    private int Px(int value) => (int)Math.Round(value * owner.DeviceDpi / 96.0);

    private void InstallBusyCard()
    {
        feedbackRoot.Controls.Add(shell); feedbackRoot.Controls.Add(busyCard); busyCard.BringToFront();
        busyCard.Controls.Add(busyTitle); busyCard.Controls.Add(busyDetail); busyCard.Controls.Add(busyProgress);
        owner.Controls.Add(feedbackRoot);
        feedbackRoot.Resize += (_, _) => PositionBusyCard();
    }

    private void PositionBusyCard()
    {
        int width = Math.Min(Px(390), Math.Max(1, feedbackRoot.ClientSize.Width - Px(24)));
        int height = Px(142);
        busyCard.SetBounds(Math.Max(0, (feedbackRoot.ClientSize.Width - width) / 2),
            Math.Max(0, (feedbackRoot.ClientSize.Height - height) / 2), width, height);
        int inner = Math.Max(1, width - Px(44));
        busyTitle.SetBounds(Px(20), Px(18), inner, Px(34));
        busyDetail.SetBounds(Px(20), Px(57), inner, Px(40));
        busyProgress.SetBounds(Px(20), Px(108), inner, Px(10));
    }

    private void ShowBusyCard(bool processing)
    {
        busyTitle.Text = processing ? "Saving product…" : "Loading products…";
        busyDetail.Text = processing ? "Please wait while your changes are saved." : "Retrieving products from your local catalogue.";
        busyProgress.MarqueeAnimationSpeed = test || !SystemInformation.IsMenuAnimationEnabled ? 0 : 25;
        busyProgress.Style = busyProgress.MarqueeAnimationSpeed == 0 ? ProgressBarStyle.Blocks : ProgressBarStyle.Marquee;
        PositionBusyCard(); busyCard.Visible = true; busyCard.BringToFront();
    }
    private string normalActionText = "";

    internal void BeginAction(Button button, string label, bool processing)
    {
        if (IsBusy) throw new InvalidOperationException("An action is already running.");
        IsBusy = true; normalActionText = button.Text;
        button.Text = label; button.BackColor = processing ? Color.FromArgb(37, 99, 235) : Muted;
        status.Text = processing ? "Processing — please wait." : "Loading products…";
        owner.UseWaitCursor = true; shell.Enabled = false; ShowBusyCard(processing);
#if BUSINESSLITE_UI_SMOKE
        if(test)
        {
            try { CaptureBusy(button,label,processing); }
            catch { EndAction(button);throw; }
        }
#endif
    }
#if BUSINESSLITE_UI_SMOKE
    private void CaptureBusy(Button button,string label,bool processing)
    {
        if(!IsBusy || shell.Enabled || button.Enabled || button.Text!=label ||
            !status.Text.Contains(processing?"Processing":"Loading"))
            throw new Exception("Busy action state was not applied.");
        string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
        if(string.IsNullOrEmpty(output)) return;
        string file=Path.Combine(output,processing?"14-state-processing.png":"15-state-loading.png");
        if(File.Exists(file)) return;
        shell.PerformLayout();contentHost.PerformLayout();footer.PerformLayout();
        var bounds=button.RectangleToScreen(button.ClientRectangle);
        if(!shell.RectangleToScreen(shell.ClientRectangle).Contains(bounds) || bounds.Width<=0 || bounds.Height<=0)
            throw new Exception("Busy action button outside viewport.");
        if(!busyCard.Visible || !busyCard.Enabled || !busyTitle.Enabled ||
            !feedbackRoot.ClientRectangle.Contains(busyCard.Bounds) || !busyCard.ClientRectangle.Contains(busyTitle.Bounds))
            throw new Exception("Readable busy card is missing or clipped.");
        feedbackRoot.PerformLayout();
        using var bitmap=new Bitmap(feedbackRoot.ClientSize.Width,feedbackRoot.ClientSize.Height);
        feedbackRoot.DrawToBitmap(bitmap,new Rectangle(Point.Empty,feedbackRoot.ClientSize));
        bitmap.Save(file,ImageFormat.Png);
    }

#endif

    internal void EndAction(Button button)
    {
        busyProgress.MarqueeAnimationSpeed = 0; busyCard.Visible = false;
        shell.Enabled = true; owner.UseWaitCursor = false;
        button.Text = normalActionText; button.BackColor = Teal; IsBusy = false;
    }
    internal void SetOutcomeButton(Button button, bool success)
    {
        button.Text = success ? "✓ Saved" : "Retry";
        button.BackColor = success ? Color.FromArgb(21, 128, 61) : Color.FromArgb(185, 28, 28);
    }
    internal void ResetOutcomeButton(Button button)
    { button.Text = normalActionText; button.BackColor = Teal; }

    // Native owned modal: no automatic dismissal for actual users.
    internal void ShowOutcome(bool success, string title, string message)
    {
        LastOutcome = success ? "success" : "failure";
        Color accent = success ? Color.FromArgb(21, 128, 61) : Color.FromArgb(185, 28, 28);
        using var dialog = new Form
        {
            Text = title,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            ClientSize = new Size(390, 208),
            BackColor = Color.White,
            Font = new Font("Segoe UI", 10),
            AutoScaleDimensions = new SizeF(96, 96),
            AutoScaleMode = AutoScaleMode.Dpi
        };
        var frame = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(22, 14, 22, 14) };
        frame.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        frame.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        frame.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        frame.Controls.Add(new Label
        {
            Text = success ? "✓" : "!",
            Font = new Font("Segoe UI", 22, FontStyle.Bold),
            ForeColor = accent,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        frame.Controls.Add(new Label { Text = title, Font = new Font("Segoe UI", 16, FontStyle.Bold), ForeColor = Ink, Dock = DockStyle.Fill }, 0, 1);
        frame.Controls.Add(new Label { Text = message, ForeColor = Muted, Dock = DockStyle.Fill }, 0, 2);
        var ok = new Button
        {
            Text = "OK",
            DialogResult = DialogResult.OK,
            BackColor = accent,
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Dock = DockStyle.Right,
            Width = 110,
            Cursor = Cursors.Hand
        };
        ok.FlatAppearance.BorderSize = 0; frame.Controls.Add(ok, 0, 3);
        dialog.Controls.Add(frame); dialog.AcceptButton = ok; dialog.CancelButton = ok;
#if BUSINESSLITE_UI_SMOKE
        Exception? captureError=null;
        if(test) dialog.Shown+=(_,_)=>dialog.BeginInvoke(new Action(()=>{
            try
            {
            string? output=Environment.GetEnvironmentVariable("BUSINESSLITE_UI_CAPTURE");
            if(!string.IsNullOrEmpty(output))
            {
                var file=Path.Combine(output,success?"12-popup-success.png":"13-popup-failure.png");
                if(!File.Exists(file))
                {
                    frame.PerformLayout();using var bitmap=new Bitmap(frame.Width,frame.Height);
                    frame.DrawToBitmap(bitmap,new Rectangle(Point.Empty,frame.Size));bitmap.Save(file,ImageFormat.Png);
                    if(!frame.ClientRectangle.Contains(frame.RectangleToClient(ok.RectangleToScreen(ok.ClientRectangle))))
                        throw new Exception("Outcome button clipped.");
                }
            }
            }
            catch(Exception ex) {captureError=ex;}
            finally {dialog.Close();}
        }));
#endif
        dialog.ShowDialog(owner);
#if BUSINESSLITE_UI_SMOKE
        if(captureError is not null) throw new InvalidOperationException("Outcome capture failed.",captureError);
#endif
    }
}
