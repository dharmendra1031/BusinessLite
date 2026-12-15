using System.Windows.Controls;
using BusinessLite.Core.Presentation;
using BusinessLite.Core.Setup;

namespace BusinessLite.Wpf;

// Translates shared workflow events into native feedback and navigation.
internal sealed class ProductWorkflowView(
    ProductListView list, Button saveButton, ActionFeedback feedback, TextBlock status,
    Action returnToOwnerLogin, Func<Task> returnToProductList) : IProductWorkflowView
{
    public void Begin(ProductAction action) =>
        feedback.BeginAction(ButtonFor(action), action == ProductAction.Save ? "Saving…" : "Loading…",
            action == ProductAction.Save);

    public void End(ProductAction action) => feedback.EndAction(ButtonFor(action));

    public void SetStatus(string message) => status.Text = message;

    public void BindRows(IReadOnlyList<StagedProduct> rows) => list.Bind(rows);

    public void ClearRows() => list.ClearRows();

    public void ReturnToOwnerLogin() => returnToOwnerLogin();

    public Task ReturnToProductListAsync() => returnToProductList();

    public void ShowOutcome(bool success, string title, string message, ProductAction? buttonAction = null)
    {
        // Successful product changes already have an inline status and list refresh.
        // Keep failure and authorization feedback explicit.
        if (success && buttonAction == ProductAction.Save) return;
        if (buttonAction is null)
        {
            feedback.ShowOutcome(success, title, message);
            return;
        }

        var button = ButtonFor(buttonAction.Value);
        feedback.SetOutcomeButton(button, success);
        try
        {
            feedback.ShowOutcome(success, title, message);
        }
        finally
        {
            feedback.ResetOutcomeButton(button);
        }
    }

    private Button ButtonFor(ProductAction action) => action switch
    {
        ProductAction.Save => saveButton,
        ProductAction.Search => list.productFind,
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };
}
