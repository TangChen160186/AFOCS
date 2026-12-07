using System.Windows;
using System.Windows.Controls;
using AFOCS.App.ViewModels;

namespace AFOCS.App.Views
{
    public partial class PermissionManagementView : Window
    {
        public PermissionManagementView()
        {
            InitializeComponent();
        }

        private void NewPasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is PermissionManagementViewModel vm)
                vm.NewPassword = ((PasswordBox)sender).Password;
        }

        private void ResetPasswordInput_PasswordChanged(object sender, RoutedEventArgs e)
        {
            if (DataContext is PermissionManagementViewModel vm)
                vm.ResetPasswordText = ((PasswordBox)sender).Password;
        }
    }
}
