////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.EntityFrameworkCore;
using NLog.Extensions.Logging;
using FileIndexingService;
using Newtonsoft.Json;
using MongoDB.Driver;
using RemoteCallLib;
using ServicesLib;
using System.Text;
using SharedLib;
using DbcLib;
using NLog;

namespace IndexingService;

/// <summary>
/// Program
/// </summary>
public class Program
{
    static readonly RealtimeMQTTClientConfigModel _confMQTT = RealtimeMQTTClientConfigModel.BuildEmpty();
    static readonly Logger logger = LogManager.Setup().LoadConfigurationFromFile().GetCurrentClassLogger();

    /// <summary>
    /// Main
    /// </summary>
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

        MongoConfigModel _mongoConf = builder.Configuration.GetSection(MongoConfigModel.Configuration).Get<MongoConfigModel>()!;
        builder.Services
            .AddSingleton(sp => new MongoClient(_mongoConf.ToString()).GetDatabase($"{_mongoConf.BusHistorySystemName}{GlobalStaticConstantsTransmission.GetModePrefix}") as IMongoDatabase);
        ;

        builder.Services
            .AddScoped<IIndexingServive, IndexingServiceImpl>()
            .AddScoped<IHistoryIndexing, HistoryImpl>()
            .AddScoped<ITraceRabbitActionsService, TraceRabbitActionsService>()
        ;

        builder.Services
            .Configure<RabbitMQConfigModel>(builder.Configuration.GetSection(RabbitMQConfigModel.Configuration))
            .Configure<MongoConfigModel>(builder.Configuration.GetSection(MongoConfigModel.Configuration))
            ;

        builder.Services.AddMemoryCache();
        /*
         ;
         */
        string connectionStorage = builder.Configuration.GetConnectionString($"IndexingServiceConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'IndexingServiceConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<IndexingServiceContext>(opt =>
            opt.UseNpgsql(connectionStorage));

        string connectionNlogsString = builder.Configuration.GetConnectionString($"NLogsConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'NLogsConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<NLogsContext>(opt =>
            opt.UseNpgsql(connectionNlogsString));

        string appName = typeof(Program).Assembly.GetName().Name ?? "AssemblyName";
        #region MQ Transmission (remote methods call)
        builder.Services.InitBus(_confMQTT, appName);

        builder.Services
            .AddScoped<IStorageTransmission, StorageTransmissionRabbit>()
            .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            ;

        builder.Services.IndexingServiceRegisterMqListeners();
        #endregion
        builder.Services.OTelRegister(appName, ["Microsoft.AspNetCore.Hosting"]);

        IHost app = builder.Build();

        await app.Services
            .GetRequiredService<ConnectionWrapperRabbitMQ>()
            .GetSingletonConnection();

        await app.RunAsync();
    }
}