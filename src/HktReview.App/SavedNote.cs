namespace HktReview.App;

public sealed class SavedNote
{
    public SavedNote(string text, Action edit, Action delete)
    {
        Text = text;
        EditCommand = new RelayCommand(edit);
        DeleteCommand = new RelayCommand(delete);
    }

    public string Text { get; }

    public RelayCommand EditCommand { get; }

    public RelayCommand DeleteCommand { get; }
}
