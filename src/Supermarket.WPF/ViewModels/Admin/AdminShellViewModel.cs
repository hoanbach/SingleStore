using CommunityToolkit.Mvvm.Input;
using Supermarket.Core.Interfaces;
using Supermarket.WPF.Navigation;

namespace Supermarket.WPF.ViewModels.Admin;

public sealed class AdminShellViewModel : SessionShellViewModel
{
    public IRelayCommand DashboardCommand { get; }
    public IRelayCommand ProductsCommand { get; }
    public IRelayCommand OrdersCommand { get; }

    public AdminShellViewModel(INavigationService navigation, IDialogService dialogs, IUserSession session)
        : base(navigation, dialogs, session, AppRegion.AdminShell)
    {
        DashboardCommand = new RelayCommand(() => NavigateTo(PageRoute.AdminDashboard), CanNavigate);
        ProductsCommand = new RelayCommand(() => NavigateTo(PageRoute.AdminProducts), CanNavigate);
        OrdersCommand = new RelayCommand(() => NavigateTo(PageRoute.AdminOrders), CanNavigate);
    }
}
