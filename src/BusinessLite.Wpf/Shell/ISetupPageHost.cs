using System.Windows.Controls;
using BusinessLite.Core.Presentation;

namespace BusinessLite.Wpf;

// The host owns window chrome, page lifetime, footer actions and validation focus.
internal interface ISetupPageHost
{
    StackPanel OpenPage(SetupPage page);
    void ShowActions(Button first, Button second, Button defaultButton, Control focus);
    void ShowSingleAction(Button button, Control focus);
    void CompleteInlinePage(Button? defaultButton, Control focus);
    void FocusField(Control control);
    void RefreshLayout();
    void RefreshTabOrder();
    void ClearValidation();
    void ShowValidation(Control control, string message);
    void ReturnToOwnerLogin();
}
