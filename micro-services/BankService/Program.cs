////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using System.Diagnostics.Metrics;
using NLog.Extensions.Logging;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using Newtonsoft.Json;
using OpenTelemetry;
using RemoteCallLib;
using BankService;
using System.Text;
using ServicesLib;
using SharedLib;
using DbcLib;
using NLog;

RealtimeMQTTClientConfigModel _confMQTT = RealtimeMQTTClientConfigModel.BuildEmpty();
Console.OutputEncoding = Encoding.UTF8;
// Early init of NLog to allow startup and exception logging, before host is built
Logger logger = LogManager.Setup().LoadConfigurationFromFile().GetCurrentClassLogger();
HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

builder.AddServiceDefaults();
builder
    .Logging
    .ClearProviders()
    .AddNLog()
    .AddOpenTelemetry(logging =>
    {
        logging.IncludeFormattedMessage = true;
        logging.IncludeScopes = true;
    });

string _environmentName = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? builder.Environment.EnvironmentName;
string _modePrefix = builder.Configuration.ReadBaseOptions(args, _environmentName);
builder.Services.AddOptions();

_confMQTT.Reload(builder.Configuration.GetSection(RealtimeMQTTClientConfigModel.Configuration).Get<RealtimeMQTTClientConfigModel>()!);
logger.Warn($"mqtt config: {JsonConvert.SerializeObject(_confMQTT)}");
builder.Services.AddSingleton(sp => _confMQTT);

builder.Services
    .Configure<RabbitMQConfigModel>(builder.Configuration.GetSection(RabbitMQConfigModel.Configuration))
    .Configure<TBankSettings>(builder.Configuration.GetSection(nameof(TBankSettings)))
;

builder.Services
    .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
    .AddScoped<IMerchantService, MerchantImplementService>()
    .AddScoped<IIndexingServive, IndexingTransmissionRabbit>()
    .AddScoped<IHistoryIndexing, HistoryTransmissionRabbit>()
    .AddScoped<IBankService, BankImplementService>()
    ;

builder.Services.AddSingleton<WebConfigModel>();
string connectionString = builder.Configuration.GetConnectionString($"BankConnection{_modePrefix}") ?? throw new InvalidOperationException($"Connection string 'BankConnection{_modePrefix}' not found.");
builder.Services.AddDbContextFactory<BankContext>(opt =>
{
    opt.UseNpgsql(connectionString);

#if DEBUG
    opt.EnableSensitiveDataLogging(true);
    opt.ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning));
#endif
});

builder.Services.AddMemoryCache();

string appName = typeof(Program).Assembly.GetName().Name ?? "AssemblyName";
#region MQ Transmission (remote methods call)
builder.Services.InitBus(_confMQTT, appName);
//
builder.Services
    .AddScoped<IWebTransmission, WebTransmissionRabbit>()
    .AddScoped<ITelegramTransmission, TelegramTransmissionRabbit>()
    .AddScoped<IHelpdeskTransmission, HelpdeskTransmissionRabbit>()
    .AddScoped<IStorageTransmission, StorageTransmissionRabbit>()
    .AddScoped<IRetailService, RetailTransmissionRabbit>()
    .AddScoped<IIdentityTransmission, IdentityTransmissionRabbit>()
    .AddScoped<IParametersStorageTransmission, ParametersStorageTransmissionRabbit>()
    .AddScoped<ICommerceTransmission, CommerceTransmissionRabbit>()
    ;
//
builder.Services.BankRegisterMqListeners();
#endregion
builder.Services.OTelRegister(appName, ["Microsoft.AspNetCore.Hosting"]);

IHost host = builder.Build();

//JobManager.Initialize();
//JobManager.JobException += JobManager_JobException;
//JobManager.JobStart += JobManager_JobStart;

//void JobManager_JobStart(JobStartInfo info)
//{
//    logger.Info($"FluentJob `{info.Name}`: started");
//}

//JobManager.JobEnd += JobManager_JobEnd;

//void JobManager_JobEnd(JobEndInfo info)
//{
//    logger.Info($"FluentJob `{info.Name}`: ended ({info.Duration})");
//}

//void JobManager_JobException(JobExceptionInfo info)
//{
//    logger.Error("An error just happened with a scheduled job: " + info.Exception);
//}

//JobManager.AddJob(
//    () => Console.WriteLine("5 minutes just passed."),
//    s => s.WithName("simple test job").ToRunEvery(5).Minutes()
//);

host.Run();