using System.Windows;
using System.Windows.Controls;
using Supermarket.WPF.ViewModels.Admin;

namespace Supermarket.WPF.Views.Admin;

public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is DashboardViewModel viewModel &&
            !viewModel.IsLoading &&
            viewModel.Summary is null &&
            !viewModel.HasError)
        {
            _ = viewModel.LoadAsync();
        }
    }
}
