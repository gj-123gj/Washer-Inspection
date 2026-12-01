using System.Windows;
using System.IO;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WasherInspectionCodex.Application;
using WasherInspectionCodex.Core;
using WasherInspectionCodex.Devices;
using WasherInspectionCodex.Persistence;
using WasherInspectionCodex.Vision;

namespace WasherInspectionCodex.UI;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _provider;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            var configuration = new ConfigurationBuilder().SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false).AddJsonFile("appsettings.local.json", optional: true).Build();
            var options = configuration.GetSection("App").Get<AppOptions>() ?? new AppOptions();
            var services = new ServiceCollection();
            services.AddSingleton(options); services.AddSingleton(options.Plc); services.AddSingleton(options.Vision);
            services.AddSingleton<ILogService>(_ => new FileLogService(Resolve(options.Storage.LogDirectory)));
            services.AddSingleton<IImageArchive>(_ => new BmpImageArchive(Resolve(options.Storage.ImageDirectory)));
            if (options.EffectiveCameraMode == CameraMode.Hik) services.AddSingleton<ICameraService, HikCameraService>();
            else services.AddSingleton<ICameraService, SimulatedCameraService>();
            if (options.EffectivePlcMode == PlcMode.S7) services.AddSingleton<IPlcService, S7PlcService>();
            else services.AddSingleton<IPlcService, SimulatedPlcService>();
            if (options.EffectiveVisionMode == VisionMode.Halcon) services.AddSingleton<IVisionInspectionService>(_ => CreateHalcon(options));
            else services.AddSingleton<IVisionInspectionService>(_ => new SimulatedVisionInspectionService(options.Vision));
            services.AddSingleton<IInspectionRepository>(_ => CreateRepository(options));
            services.AddSingleton<DetectionCoordinator>(); services.AddSingleton<MainWindow>();
            _provider = services.BuildServiceProvider();
            var window = _provider.GetRequiredService<MainWindow>(); MainWindow = window; window.Show();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"应用程序启动失败：{ex.Message}\n\n{ex}", "启动失败", MessageBoxButton.OK, MessageBoxImage.Error); Shutdown(-1);
        }
    }
    private static HalconWasherInspectionService CreateHalcon(AppOptions options)
    {
        var path = Resolve(options.TemplatePath);
        return new HalconWasherInspectionService(options.Vision, File.Exists(path) ? path : null);
    }
    private static IInspectionRepository CreateRepository(AppOptions options) => options.Storage.Provider.Trim().ToUpperInvariant() switch
    {
        "SQLITE" => new SqliteInspectionRepository(Resolve(options.Storage.DatabasePath)),
        "SQLSERVER" => new SqlInspectionRepository(options.Storage.ConnectionString),
        "INMEMORY" => new InMemoryInspectionRepository(),
        var provider => throw new InvalidOperationException($"不支持的数据存储提供程序：{provider}。可选值为 SQLite、SqlServer、InMemory。")
    };
    private static string Resolve(string path) => Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
    protected override void OnExit(ExitEventArgs e)
    {
        if (_provider is not null)
        {
            try { _provider.GetService<DetectionCoordinator>()?.DisposeAsync().AsTask().GetAwaiter().GetResult(); } catch { }
            _provider.Dispose();
        }
        base.OnExit(e);
    }
}
