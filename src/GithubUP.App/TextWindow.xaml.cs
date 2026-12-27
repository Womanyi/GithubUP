using System.Windows;

namespace GithubUP.App;

public partial class TextWindow : Window
{
    public TextWindow(string title, string text)
    {
        InitializeComponent();
        Title = title;
        Header.Text = title;
        Body.Text = text;
        Body.CaretIndex = 0;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
