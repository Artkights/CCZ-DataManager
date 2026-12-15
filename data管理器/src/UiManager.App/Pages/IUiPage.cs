using UiManager.Core.Commit;

namespace UiManager.App.Pages;

public interface IUiPage
{
    string PageTitle { get; }
    Control View { get; }
    bool HasChanges { get; }
    int ChangeCount { get; }
    IReadOnlyList<FileChange> BuildChanges();
    void ApplyFilter(string text);
    void DiscardChanges();
}
