using System.Windows.Markup;

namespace BusinessLite.Wpf;

// Localized XAML labels; language selection is already established at login.
// Business data, amounts and persisted identifiers are deliberately untouched.
[MarkupExtensionReturnType(typeof(string))]
public sealed class ShopTextExtension : MarkupExtension
{
    public string English { get; set; } = "";
    public string Hindi { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => ShopUi.Text(English, Hindi);
}
