////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.EntityFrameworkCore;
using NLog.Extensions.Logging;
using Newtonsoft.Json;
using RemoteCallLib;
using System.Text;
using ServicesLib;
using SharedLib;
using DbcLib;
using NLog;

namespace KladrService;

public class Program
{
    static readonly RealtimeMQTTClientConfigModel _confMQTT = RealtimeMQTTClientConfigModel.BuildEmpty();
    static readonly Logger logger = LogManager.GetCurrentClassLogger();

    public static async Task Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        HostApplicationBuilder builder = Host
            .CreateApplicationBuilder(args)
            .AddServiceDefaults();

        // NLog: Setup NLog for Dependency injection
        builder.Logging
            .ClearProviders()
            .AddNLog()
            .AddOpenTelemetry(logging =>
            {
                logging.IncludeFormattedMessage = true; logging.IncludeScopes = true;
            });

        string _environmentName = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? "Other";
        string _modePrefix = builder.Configuration.ReadBaseOptions(args, _environmentName);
        builder.Services.AddOptions();

        _confMQTT.Reload(builder.Configuration.GetSection(RealtimeMQTTClientConfigModel.Configuration).Get<RealtimeMQTTClientConfigModel>()!);
        logger.Warn($"mqtt config: {JsonConvert.SerializeObject(_confMQTT)}");
        builder.Services
            .AddSingleton(sp => _confMQTT)
            .InitCache($"RedisConnectionString{_modePrefix}");

        builder.Services
            .Configure<RabbitMQConfigModel>(builder.Configuration.GetSection(RabbitMQConfigModel.Configuration))
            ;

        builder.Services
            .AddScoped<IKladrService, KladrServiceImpl>()
            .AddScoped<IKladrNavigationService, KladrNavigationServiceImpl>()
            ;

        builder.Services.AddMemoryCache();

        RabbitMQConfigModel _mqConf = builder.Configuration.GetSection(RabbitMQConfigModel.Configuration).Get<RabbitMQConfigModel>() ?? throw new Exception("RabbitMQ not config");

        string connectionStorage = builder.Configuration.GetConnectionString($"KladrConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'KladrConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<KladrContext>(opt =>
            opt.UseNpgsql(connectionStorage));

        string appName = typeof(Program).Assembly.GetName().Name ?? "AssemblyName";
        #region MQ Transmission (remote methods call)
        builder.Services.InitBus(_confMQTT, appName);

        builder.Services.KladrRegisterMqListeners();
        builder.Services
            .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            ;
        #endregion
        builder.Services.OTelRegister(appName, ["Microsoft.AspNetCore.Hosting"]);

        builder.Services.AddHttpClient(HttpClientsNamesEnum.RabbitMqManagement.ToString(), cc =>
        {
            cc.BaseAddress = new Uri($"http://{_mqConf.HostName}:{_mqConf.PortManagementPlugin}/");
            string authenticationString = $"{_mqConf.UserName}:{_mqConf.Password}";
            string base64EncodedAuthenticationString = Convert.ToBase64String(Encoding.ASCII.GetBytes(authenticationString));
            cc.DefaultRequestHeaders.Add("Authorization", $"Basic {base64EncodedAuthenticationString}");
        });

        IHost host = builder.Build();

        await host.Services
            .GetRequiredService<ConnectionWrapperRabbitMQ>()
            .GetSingletonConnection();

        host.Run();
    }
}