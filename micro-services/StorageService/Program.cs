////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System.Diagnostics.Metrics;
using NLog.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Newtonsoft.Json;
using MongoDB.Driver;
using OpenTelemetry;
using RemoteCallLib;
using System.Text;
using ServicesLib;
using SharedLib;
using DbcLib;
using NLog;

namespace StorageService;

/// <summary>
/// Program
/// </summary>
public class Program
{
    static readonly RealtimeMQTTClientConfigModel _confMQTT = RealtimeMQTTClientConfigModel.BuildEmpty();
    /// <summary>
    /// Main
    /// </summary>
    public static async Task Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);
        Logger logger = LogManager.Setup().LoadConfigurationFromFile().GetCurrentClassLogger();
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
            .Configure<MongoConfigModel>(builder.Configuration.GetSection(MongoConfigModel.Configuration))
            .Configure<WebConfigModel>(builder.Configuration.GetSection(WebConfigModel.Configuration))
            ;

        builder.Services.AddSingleton<WebConfigModel>();
        builder.Services.AddMemoryCache();

        string connectionStorage = builder.Configuration.GetConnectionString($"CloudParametersConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'CloudParametersConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<StorageContext>(opt =>
            opt.UseNpgsql(connectionStorage));

        string connectionNlog = builder.Configuration.GetConnectionString($"NLogsConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'NLogsConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<NLogsContext>(opt =>
            {
                opt.UseNpgsql(connectionNlog);
#if DEBUG
                opt.EnableSensitiveDataLogging(true);
                opt.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
#endif
            });

        MongoConfigModel _mongoConf = builder.Configuration.GetSection(MongoConfigModel.Configuration).Get<MongoConfigModel>()!;
        builder.Services
            .AddSingleton(sp => new MongoClient(_mongoConf.ToString()).GetDatabase($"{_mongoConf.BusHistorySystemName}{GlobalStaticConstantsTransmission.GetModePrefix}") as IMongoDatabase);
        ;

        builder.Services
            .AddScoped<IParametersStorage, ParametersStorage>()
            .AddScoped<IFilesStorage, StorageFilesImpl>()
            .AddScoped<ILogsService, LogsNavigationImpl>()
            ;
        string appName = typeof(Program).Assembly.GetName().Name ?? "AssemblyName";
        #region MQ Transmission (remote methods call)
        builder.Services.InitBus(_confMQTT, appName);

        builder.Services
            .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            .AddScoped<IHelpdeskTransmission, HelpdeskTransmissionRabbit>()
            .AddScoped<ITelegramTransmission, TelegramTransmissionRabbit>()
            .AddScoped<IIdentityTransmission, IdentityTransmissionRabbit>()
            .AddScoped<ICommerceTransmission, CommerceTransmissionRabbit>()
            .AddScoped<IWebTransmission, WebTransmissionRabbit>()
            .AddScoped<IIndexingServive, IndexingTransmissionRabbit>()
            .AddScoped<IHistoryIndexing, HistoryTransmissionRabbit>()
            ;
        //
        builder.Services.StorageRegisterMqListeners();
        #endregion
        builder.Services.OTelRegister(appName, ["Microsoft.AspNetCore.Hosting"]);
        
        IHost app = builder.Build();

        using (IServiceScope ss = app.Services.CreateScope())
        {
            IDbContextFactory<NLogsContext> logsDbFactory = ss.ServiceProvider.GetRequiredService<IDbContextFactory<NLogsContext>>();
            NLogsContext ctx = await logsDbFactory.CreateDbContextAsync();
            await ctx.Logs.AnyAsync();

            WebConfigModel wc_main = ss.ServiceProvider.GetRequiredService<WebConfigModel>();
            IWebTransmission webRemoteCall = ss.ServiceProvider.GetRequiredService<IWebTransmission>();
            TelegramBotConfigModel wc_remote = await webRemoteCall.GetWebConfigAsync();
            if (Uri.TryCreate(wc_remote.BaseUri, UriKind.Absolute, out _))
                wc_main.Update(wc_remote.BaseUri);
        }

        await app.Services
            .GetRequiredService<ConnectionWrapperRabbitMQ>()
            .GetSingletonConnection();

        await app.RunAsync();
    }
}