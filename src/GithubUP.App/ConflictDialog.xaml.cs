using System.Windows;
using GithubUP.Core;

namespace GithubUP.App;

public partial class ConflictDialog : Window
{
    public AssetConflictPolicy Policy { get; private set; } = AssetConflictPolicy.Ask;

    public ConflictDialog(AssetConflictRequest request)
    {
        InitializeComponent();
        MessageText.Text = $"附件「{request.AssetName}」已经存在" + (request.ExistingSize > 0 ? $"（旧附件 {TaskManager.FormatBytes(request.ExistingSize)}）。" : "。");
    }

    private void Overwrite_Click(object sender, RoutedEventArgs e)
    {
        Policy = AssetConflictPolicy.Overwrite;
        DialogResult = true;
    }

    private void Rename_Click(object sender, RoutedEventArgs e)
    {
        Policy = AssetConflictPolicy.Rename;
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Policy = AssetConflictPolicy.Ask;
        DialogResult = false;
    }
}
