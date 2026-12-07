using System.Windows;

namespace AFOCS.App.Views;

public partial class MessageDialogView : Window
{
    public MessageDialogView()
    {
        InitializeComponent();
    }

    private void OkButton_Click(object sender, RoutedEventArgs e) => Close();
}
