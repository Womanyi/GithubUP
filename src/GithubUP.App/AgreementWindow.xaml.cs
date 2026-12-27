using System.Windows;
using GithubUP.Core;

namespace GithubUP.App;

public partial class AgreementWindow : Window
{
    public AgreementWindow()
    {
        InitializeComponent();
        AgreementText.Text = "【用户协议】\n" + Docs.ReadUserAgreement() + "\n\n\n【免责声明】\n" + Docs.ReadDisclaimer();
        AgreementText.CaretIndex = 0;
    }

    private void AgreeCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (AcceptButton is not null)
        {
            AcceptButton.IsEnabled = AgreeCheck.IsChecked == true;
        }
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (AgreeCheck.IsChecked != true)
        {
            return;
        }

        var settings = AppHost.Settings.Current;
        settings.AgreementAccepted = true;
        settings.AgreementAcceptedVersion = AppPaths.Version;
        AppHost.Settings.Save(settings);
        DialogResult = true;
    }

    private void Decline_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
    }
}
