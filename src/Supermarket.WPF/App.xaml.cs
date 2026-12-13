using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using Supermarket.Core.Interfaces;
using Supermarket.Core.Services;
using Supermarket.Infrastructure.Data;
using Supermarket.Infrastructure.Repositories;
using Supermarket.WPF.Navigation;
using Supermarket.WPF.ViewModels;
using Supermarket.WPF.ViewModels.Admin;
using Supermarket.WPF.ViewModels.Customer;
using Supermarket.WPF.ViewModels.Login;

namespace Supermarket.WPF;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // App là composition root; chỉ đăng ký cửa sổ đã có, nghiệp vụ sẽ bổ sung đúng milestone.
        var services = new ServiceCollection();
        ConfigureServices(services);
        _serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });

        MainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        MainWindow.Show();
    }

    internal static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<MainWindow>();
        // Một phiên RAM dùng chung cho toàn ứng dụng; không mở SQL khi đăng ký.
        services.AddSingleton<IUserSession, UserSession>();
        services.AddSingleton<INavigationService, NavigationService>();
        services.AddSingleton<IDialogService>(provider => new DialogService(
            provider.GetRequiredService<IUserSession>(), () => Current.MainWindow));
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<LoginViewModel>();
        services.AddScoped<AdminShellViewModel>();
        services.AddScoped<DashboardViewModel>();
        services.AddScoped<CustomerShellViewModel>();
        // Đăng ký factory, chưa đọc cấu hình hoặc kết nối SQL khi mở giao diện.
        services.AddSingleton(_ => SqlConnectionFactory.FromEnvironment("SUPERMARKET_DB_CONNECTION_STRING"));
        services.AddSingleton<Func<SqlConnectionFactory>>(provider =>
            () => provider.GetRequiredService<SqlConnectionFactory>());
        services.AddSingleton<IUserRepository, UserRepository>();
        services.AddSingleton<IStatisticsRepository, StatisticsRepository>();
        services.AddSingleton<AuthService>();
        services.AddSingleton<StatisticsService>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }
}
