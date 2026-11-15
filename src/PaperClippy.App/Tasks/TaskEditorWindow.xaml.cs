using System.Windows;

namespace PaperClippy.App.Tasks;

public partial class TaskEditorWindow : Window
{
    public TaskEditorWindow(TaskEditorViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        // Ready to type straight away: this is the "quick add" path.
        TitleBox.Focus();
        TitleBox.SelectAll();
    }
}
