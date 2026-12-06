using System.Windows.Controls;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Renders only an already authorized business snapshot.
internal sealed partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }

    internal DashboardView(OwnerBusinessPreview selected) : this()
    {
        DataContext = new DashboardViewModel(selected);
    }

    internal void ResizeFor(StackPanel body)
    {
        double width = NativeLayout.FitWidth(body, 440);
        businessCard.Width = width;
        modulesCard.Width = width;
    }
}
