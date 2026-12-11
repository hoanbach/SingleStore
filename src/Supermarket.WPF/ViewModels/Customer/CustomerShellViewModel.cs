using CommunityToolkit.Mvvm.Input;
using Supermarket.Core.Interfaces;
using Supermarket.WPF.Navigation;

namespace Supermarket.WPF.ViewModels.Customer;

public sealed class CustomerShellViewModel : SessionShellViewModel
{
    public IRelayCommand ShoppingCommand { get; }
    public IRelayCommand CartCommand { get; }
    public IRelayCommand HistoryCommand { get; }

    public CustomerShellViewModel(INavigationService navigation, IDialogService dialogs, IUserSession session)
        : base(navigation, dialogs, session, AppRegion.CustomerShell)
    {
        ShoppingCommand = new RelayCommand(() => NavigateTo(PageRoute.CustomerShopping), CanNavigate);
        CartCommand = new RelayCommand(() => NavigateTo(PageRoute.CustomerCart), CanNavigate);
        HistoryCommand = new RelayCommand(() => NavigateTo(PageRoute.CustomerHistory), CanNavigate);
    }
}
