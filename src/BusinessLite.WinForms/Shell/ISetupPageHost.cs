using BusinessLite.Core.Presentation;

namespace BusinessLite.WinForms;

// The host owns window chrome, page lifetime, footer actions and validation focus.
internal interface ISetupPageHost
{
    FlowLayoutPanel OpenPage(SetupPage page);
    int ContentWidth { get; }
    int Dpi { get; }
    void ShowActions(Button first, Button second, Button defaultButton, Control focus);
    void ShowSingleAction(Button button, Control focus);
    void CompleteInlinePage(Button? defaultButton, Control focus);
    void FocusField(Control control);
    void RefreshLayout();
    void ClearValidation();
    void ShowValidation(Control control, string message);
    void ReturnToOwnerLogin();
}
