using CommunityToolkit.Mvvm.Input;
using Supermarket.Core.Interfaces;
using Supermarket.WPF.Navigation;

namespace Supermarket.WPF.ViewModels.Admin;

public sealed class AdminShellViewModel : SessionShellViewModel
{
    private readonly DashboardViewModel _dashboard;

    public IRelayCommand DashboardCommand { get; }
    public IRelayCommand ProductsCommand { get; }
    public IRelayCommand OrdersCommand { get; }

    public override object? CurrentPageViewModel =>
        CurrentPage == PageRoute.AdminDashboard ? _dashboard : null;

    public AdminShellViewModel(INavigationService navigation, IDialogService dialogs, IUserSession session,
        DashboardViewModel dashboard)
        : base(navigation, dialogs, session, AppRegion.AdminShell)
    {
        _dashboard = dashboard ?? throw new ArgumentNullException(nameof(dashboard));
        DashboardCommand = new RelayCommand(() => NavigateTo(PageRoute.AdminDashboard), CanNavigate);
        ProductsCommand = new RelayCommand(() => NavigateTo(PageRoute.AdminProducts), CanNavigate);
        OrdersCommand = new RelayCommand(() => NavigateTo(PageRoute.AdminOrders), CanNavigate);
    }
}
