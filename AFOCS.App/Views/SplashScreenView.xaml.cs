using System.Collections.Specialized;
using System.Windows;
using System.Windows.Threading;
using AFOCS.App.ViewModels;
using MahApps.Metro.Controls;

namespace AFOCS.App.Views
{
    public partial class SplashScreenView : MetroWindow
    {
        public SplashScreenView()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.OldValue is SplashScreenViewModel oldVm)
                oldVm.LogMessages.CollectionChanged -= OnLogMessagesChanged;

            if (e.NewValue is SplashScreenViewModel vm)
                vm.LogMessages.CollectionChanged += OnLogMessagesChanged;
        }

        private void OnLogMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action != NotifyCollectionChangedAction.Add) return;

            // 等 ItemsControl 生成新项并完成布局后再滚动到底部
            Dispatcher.BeginInvoke(
                new Action(() => LogScrollViewer.ScrollToEnd()),
                DispatcherPriority.Background);
        }
    }
}
