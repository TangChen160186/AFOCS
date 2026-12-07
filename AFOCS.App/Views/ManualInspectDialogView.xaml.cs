using System.Windows;
using System.Windows.Input;
using AFOCS.App.ViewModels;

namespace AFOCS.App.Views;

public partial class ManualInspectDialogView : Window
{
    private ManualInspectDialogViewModel? _vm;

    public ManualInspectDialogView()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void HSmart_OnLoaded(object sender, RoutedEventArgs e)
    {
        _vm = DataContext as ManualInspectDialogViewModel;
        if (_vm == null)
        {
            Close();
            return;
        }

        _vm.SetHalconControl(HSmart);
    }

    private void FinishButton_Click(object sender, RoutedEventArgs e)
    {
        _vm?.Finish();
        Close();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _vm?.Cancel();
        Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _vm?.Cancel();
            Close();
        }
    }
}
