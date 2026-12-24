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
using RemoteCallLib;
using OpenTelemetry;
using Telegram.Bot;
using System.Text;
using ServicesLib;
using SharedLib;
using DbcLib;
using NLog;

namespace TelegramBotService;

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
           .Configure<BotConfiguration>(builder.Configuration.GetSection(BotConfiguration.Configuration))
       ;
        builder.Services.AddHttpClient(HttpClientsNamesEnum.Wappi.ToString(), cc =>
        {
            cc.BaseAddress = new Uri("https://wappi.pro/");
        });
        builder.Services.AddMemoryCache();
        builder.Services.AddSingleton<TelegramBotConfigModel>();

        string connectionIdentityString = builder.Configuration.GetConnectionString($"TelegramBotConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'TelegramBotConnection{_modePrefix}' not found.");
        builder.Services.AddDbContextFactory<TelegramBotContext>(opt =>
        {
            opt.UseNpgsql(connectionIdentityString);

#if DEBUG
            opt.EnableSensitiveDataLogging(true);
            opt.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
#endif
        });

        // Register named HttpClient to benefits from IHttpClientFactory
        // and consume it with ITelegramBotClient typed client.
        // More read:
        //  https://docs.microsoft.com/en-us/aspnet/core/fundamentals/http-requests?view=aspnetcore-5.0#typed-clients
        //  https://docs.microsoft.com/en-us/dotnet/architecture/microservices/implement-resilient-applications/use-httpclientfactory-to-implement-resilient-http-requests
        builder.Services.AddHttpClient("telegram_bot_client")
                .AddTypedClient<ITelegramBotClient>((httpClient, sp) =>
                {
                    BotConfiguration? botConfig = sp.GetConfiguration<BotConfiguration>();
                    TelegramBotClientOptions options = new(botConfig.BotToken);
                    return new TelegramBotClient(options, httpClient);
                });

        builder.Services
            .AddScoped<ITelegramBotService, TelegramBotServiceImplement>()
            .AddScoped<StoreTelegramService>()
            .AddScoped<UpdateHandler>()
            .AddScoped<ReceiverService>()
            ;

        builder.Services.AddHostedService<PollingService>();

        #region Telegram dialog - handlers answer to incoming messages
        builder.Services.AddScoped<ITelegramDialogService, DefaultTelegramDialogHandle>();
        #endregion

        string appName = typeof(Program).Assembly.GetName().Name ?? "AssemblyName";
        #region MQ Transmission (remote methods call)
        builder.Services.InitBus(_confMQTT, appName);

        builder.Services
            .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            .AddScoped<IIndexingServive, IndexingTransmissionRabbit>()
            .AddScoped<IHistoryIndexing, HistoryTransmissionRabbit>()
            .AddScoped<IWebTransmission, WebTransmissionRabbit>()
            .AddScoped<IHelpdeskTransmission, HelpdeskTransmissionRabbit>()
            .AddScoped<IStorageTransmission, StorageTransmissionRabbit>()
            .AddScoped<IRetailService, RetailTransmissionRabbit>()
            .AddScoped<IParametersStorageTransmission, ParametersStorageTransmissionRabbit>()
            .AddScoped<IIdentityTransmission, IdentityTransmissionRabbit>()
            ;
        //
        builder.Services.TelegramBotRegisterMqListeners();
        #endregion
        builder.Services.OTelRegister(appName, ["Microsoft.AspNetCore.Hosting"]);

        IHost app = builder.Build();

        using (IServiceScope ss = app.Services.CreateScope())
        {
            TelegramBotConfigModel wc_main = ss.ServiceProvider.GetRequiredService<TelegramBotConfigModel>();
            IWebTransmission webRemoteCall = ss.ServiceProvider.GetRequiredService<IWebTransmission>();
            TelegramBotConfigModel wc_remote = await webRemoteCall.GetWebConfigAsync();
            wc_main.Update(wc_remote);
        }

        await app.Services
            .GetRequiredService<ConnectionWrapperRabbitMQ>()
            .GetSingletonConnection();

        app.Run();
    }
}