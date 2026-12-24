using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Diagnostics.Metrics;
using Google.Apis.Auth.OAuth2;
using NLog.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Newtonsoft.Json;
using FirebaseAdmin;
using OpenTelemetry;
using RemoteCallLib;
using ServicesLib;
using System.Text;
using SharedLib;
using DbcLib;
using NLog;

namespace FirebaseService;

/// <summary>
/// Program
/// </summary>
public class Program
{
    /// <summary>
    /// Main
    /// </summary>
    public static async Task Main(string[] args)
    {
        RealtimeMQTTClientConfigModel _confMQTT = RealtimeMQTTClientConfigModel.BuildEmpty();
        Console.OutputEncoding = Encoding.UTF8;
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

        Logger logger = LogManager.GetCurrentClassLogger();
        builder.AddServiceDefaults();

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
        builder.Services.AddSingleton(sp => _confMQTT);

        builder.Services
            .Configure<RabbitMQConfigModel>(builder.Configuration.GetSection(RabbitMQConfigModel.Configuration))
            .Configure<FirebaseSDKConfigModel>(builder.Configuration.GetSection(FirebaseSDKConfigModel.Configuration))
            ;

        builder.Services.AddMemoryCache();

        FirebaseSDKConfigModel _firebaseConf = builder.Configuration.GetSection(FirebaseSDKConfigModel.Configuration).Get<FirebaseSDKConfigModel>() ?? throw new Exception("FirebaseSDK not config");
        if (!_firebaseConf.IsValid())
            throw new Exception("FirebaseSDK config: not valid!");

        FirebaseApp.Create(new AppOptions()
        {
            Credential = GoogleCredential.GetApplicationDefault(),
            ProjectId = _firebaseConf.ProjectId,
        });

        RabbitMQConfigModel _mqConf = builder.Configuration.GetSection(RabbitMQConfigModel.Configuration).Get<RabbitMQConfigModel>() ?? throw new Exception("RabbitMQ not config");

        string connectionStorage = builder.Configuration.GetConnectionString($"FirebaseConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'FirebaseConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<FirebaseContext>(opt =>
            opt.UseNpgsql(connectionStorage));

        builder.Services
            .AddScoped<IFirebaseService, FirebaseServiceImplement>()
            ;

        string appName = typeof(Program).Assembly.GetName().Name ?? "AssemblyName";
        #region MQ Transmission (remote methods call)
        builder.Services.InitBus(_confMQTT, appName);

        builder.Services
            .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            .AddScoped<IHistoryIndexing, HistoryTransmissionRabbit>()
            ;

        builder.Services.FirebaseRegisterMqListeners();
        #endregion
        builder.Services.OTelRegister(appName, ["Microsoft.AspNetCore.Hosting"]);
        
        IHost host = builder.Build();

        await host.Services
            .GetRequiredService<ConnectionWrapperRabbitMQ>()
            .GetSingletonConnection();

        host.Run();
    }
}