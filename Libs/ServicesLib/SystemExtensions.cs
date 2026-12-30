////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Diagnostics.Metrics;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;
using OpenTelemetry;
using RemoteCallLib;
using SharedLib;
using NLog;

namespace ServicesLib;

/// <inheritdoc/>
public static partial class SystemExtensions
{
    static readonly Logger logger = LogManager.GetCurrentClassLogger();

    /// <inheritdoc/>
    public static void ReadSecrets(this ConfigurationManager confManager, string secretDirName)
    {
        string secretPath = Path.Combine("..", secretDirName);
        DirectoryInfo di = new(secretPath);
        string lastDI = di.FullName;
        for (int i = 0; i < 5 && !di.Exists; i++)
        {
            logger.Info($"файл секретов не найден (продолжение следует...): {di.FullName}");
            secretPath = Path.Combine("..", secretPath);
            di = new(secretPath);

            if (lastDI.Equals(di.FullName))
                break;

            lastDI = di.FullName;
        }

        if (Directory.Exists(secretPath))
        {
            logger.Info($"поиск секретов в директории: {secretPath}");
            foreach (string secret in Directory.GetFiles(secretPath, $"*.json"))
            {
                string path_load = Path.GetFullPath(secret);
                logger.Warn($"!secret load: {path_load}");
                confManager.AddJsonFile(path_load, optional: true, reloadOnChange: false);
            }
        }
        else
            logger.Debug($"секреты `{secretDirName}` не найдены (совсем)");
    }

    /// <inheritdoc/>
    public static string ReadBaseOptions(this ConfigurationManager confManager, string[] args, string dotnetEnvironment, string prefixSecrets = "")
    {
        string _modePrefix = Environment.GetEnvironmentVariable(nameof(GlobalStaticConstantsTransmission.TransmissionQueueNamePrefix)) ?? "";
        logger.Warn($"init main: dotnet-env:[{dotnetEnvironment}] prefix-secrets:[{prefixSecrets}] mode-prefix:[{_modePrefix}]");
        if (!string.IsNullOrWhiteSpace(_modePrefix) && !GlobalStaticConstantsTransmission.TransmissionQueueNamePrefix.EndsWith(_modePrefix))
        {
            GlobalStaticConstantsTransmission.TransmissionQueueNamePrefix += _modePrefix.Trim();
            GlobalStaticConstantsTransmission.TransmissionQueueNamePrefixMQTT += _modePrefix.Trim();
        }
        logger.Warn($"{nameof(GlobalStaticConstantsTransmission.TransmissionQueueNamePrefix)}: {Environment.GetEnvironmentVariable(nameof(GlobalStaticConstantsTransmission.TransmissionQueueNamePrefix))}");

        string currentDirName = Directory.GetCurrentDirectory();

        confManager.SetBasePath(currentDirName);
        string path_load = Path.Combine(currentDirName, "appsettings.json");
        if (Path.Exists(path_load))
        {
            confManager.AddJsonFile(path_load, optional: true, reloadOnChange: false);
            logger.Warn($"load config: {path_load}");
        }
        path_load = Path.Combine(currentDirName, $"appsettings.{dotnetEnvironment}.json");
        if (Path.Exists(path_load))
        {
            confManager.AddJsonFile(path_load, optional: true, reloadOnChange: false);
            logger.Warn($"load config: {path_load}");
        }
        else
            logger.Debug($"отсутствует: {path_load}");


        confManager.ReadSecrets($"secrets{prefixSecrets}");
        if (!string.IsNullOrWhiteSpace(_modePrefix))
            confManager.ReadSecrets($"secrets{prefixSecrets}{_modePrefix}");

        confManager.AddEnvironmentVariables();
        confManager.AddCommandLine(args);
        return _modePrefix;
    }

    /// <inheritdoc/>
    public static IServiceCollection InitCache(this IServiceCollection services, string _redisConnectionString)
    {
        services
            .AddStackExchangeRedisCache(options => { options.Configuration = _redisConnectionString; })
            .AddSingleton<IManualCustomCacheService, ManualCustomCacheService>();

        return services;
    }

    /// <inheritdoc/>
    public static IServiceCollection InitBus(this IServiceCollection services, RealtimeMQTTClientConfigModel _confMQTT, string appName)
    {
        services.AddSingleton<ConnectionWrapperRabbitMQ>();
        services.AddSingleton<RabbitMQ.Client.ConnectionFactory>(sp =>
        {
            IOptions<RabbitMQConfigModel> rabbitConf = sp.GetRequiredService<IOptions<RabbitMQConfigModel>>();
            return new()
            {
                ClientProvidedName = rabbitConf.Value.ClientProvidedName,
                HostName = rabbitConf.Value.HostName,
                UserName = rabbitConf.Value.UserName,
                Password = rabbitConf.Value.Password
            };
        });

        services
            .AddKeyedSingleton(nameof(RabbitClient), rabbitImplement)
            .AddSingleton<IMQStandardClientExtRPC>(x => new ClientMQTT(x.GetRequiredService<RealtimeMQTTClientConfigModel>(), x.GetRequiredService<ILogger<ClientMQTT>>(), appName))
       ;

        return services;

        IMQStandardClientRPC rabbitImplement(IServiceProvider provider, object? arg2)
        {
            return new RabbitClient(
                provider.GetRequiredService<IOptions<RabbitMQConfigModel>>(),
                provider.GetRequiredService<ILogger<RabbitClient>>(),
                _confMQTT,
                provider.GetRequiredService<ConnectionWrapperRabbitMQ>(),
                appName);
        }
    }

    /// <inheritdoc/>
    public static IServiceCollection OTelRegister(this IServiceCollection services, string appName, string[]? meterNames)
    {
        // Custom metrics for the application
        Meter greeterMeter = new($"OTel.{appName}", "1.0.0");
        OpenTelemetryBuilder otel = services.AddOpenTelemetry();

        // Add Metrics for ASP.NET Core and our custom metrics and export via OTLP
        otel.WithMetrics(metrics =>
        {
            // Metrics provider from OpenTelemetry
            metrics.AddAspNetCoreInstrumentation();
            //Our custom metrics
            metrics.AddMeter(greeterMeter.Name);
            if (meterNames is not null)
                metrics.AddMeter(meterNames);
        });

        // Add Tracing for ASP.NET Core and our custom ActivitySource and export via OTLP
        otel.WithTracing(tracing =>
        {
            tracing.AddAspNetCoreInstrumentation();
            tracing.AddSource($"OTel.{appName}");
            tracing.AddHttpClientInstrumentation();
        });

        return services;
    }
}