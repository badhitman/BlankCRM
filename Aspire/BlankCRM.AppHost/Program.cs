using Microsoft.Extensions.Configuration;
using ServicesLib;
using System.Text;
using SharedLib;
using Aspire.Hosting.Dotnet;

namespace DesignerApp.AppHost;

/// <summary>
/// Program
/// </summary>
public class Program
{
    /// <summary>
    /// Main
    /// </summary>
    public static void Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        IDistributedApplicationBuilder builder = DistributedApplication.CreateBuilder(args);

        string _environmentName = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? builder.Environment.EnvironmentName;
        string _modePrefix = builder.Configuration.ReadBaseOptions(args, _environmentName);

        List<KeyValuePair<string, string?>> smtpConfig = [.. builder.Configuration
            .GetChildren()
            .Where(x => x.Path.Equals(SmtpConfigModel.Configuration, StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.AsEnumerable())];

        List<KeyValuePair<string, string?>> rabbitConfig = [.. builder.Configuration
            .GetChildren()
            .Where(x => x.Path.Equals(RabbitMQConfigModel.Configuration, StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.AsEnumerable())];

        List<KeyValuePair<string, string?>> mongoConfig = [.. builder.Configuration
            .GetChildren()
            .Where(x => x.Path.Equals(MongoConfigModel.Configuration, StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.AsEnumerable())];

        List<KeyValuePair<string, string?>> botTelegramConfig = [.. builder.Configuration
            .GetChildren()
            .Where(x => x.Path.Equals(BotConfiguration.Configuration, StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.AsEnumerable())];

        List<KeyValuePair<string, string?>> apiAccessConfig = [.. builder.Configuration
            .GetChildren()
            .Where(x => x.Path.Equals(RestApiConfigBaseModel.Configuration, StringComparison.OrdinalIgnoreCase))
            .SelectMany(x => x.AsEnumerable())];

        /* apiAccess
        //IResourceBuilder<RabbitMQServerResource> rabbit = builder.AddRabbitMQ("rabbit")
        //    //.WithImageTag("latest")
        //    //.WithLifetime(ContainerLifetime.Persistent)
        //    .WithManagementPlugin()
        //    .WithBindMount("VolumeMount.AppHost-rabbit-data", "/var/lib/rabbitmq");

        //IResourceBuilder<RedisResource> cache = builder.AddRedis("cache")
        //    .WithImageTag("latest")
        //    //.WithLifetime(ContainerLifetime.Persistent)
        //    .WithClearCommand()
        //    .WithBindMount("VolumeMount.AppHost-redis-data", "/data");

        //IResourceBuilder<MongoDBServerResource> mongo = builder.AddMongoDB("mongo")
        //    .WithImageTag("latest")
        //    .WithMongoExpress()
        //    //.WithLifetime(ContainerLifetime.Persistent)
        //    .WithBindMount("VolumeMount.AppHost-mongo-data", "/data/db");

        //IResourceBuilder<PostgresServerResource> postgress = builder.AddPostgres("postgress")
        //    .WithImageTag("latest")
        //    //.WithLifetime(ContainerLifetime.Persistent)
        //    .WithPgAdmin()
        //    .WithPgWeb()
        //    .WithBindMount("VolumeMount.AppHost-postgress-data", "/var/lib/postgresql/data");

        //IResourceBuilder<ParameterResource> envWithAspire = builder.AddParameter("WithAspire");

        //IResourceBuilder<ProjectResource> InfrastructureWait(IResourceBuilder<ProjectResource> sender)
        //{
        //    return sender.WithReference(cache)
        //    .WaitFor(cache)
        //    .WithReference(mongo)
        //    .WaitFor(mongo)
        //    .WithReference(rabbit)
        //    .WaitFor(rabbit)
        //    .WithReference(postgress)
        //    .WaitFor(postgress)

        //    .WithEnvironment(GlobalStaticConstants.AspireOrchestration, envWithAspire);
        //}
        */

        IResourceBuilder<IResourceWithConnectionString> redisConnectionStr = builder.AddConnectionString($"RedisConnectionString{_modePrefix}");
        IResourceBuilder<IResourceWithConnectionString> identityConnectionStr = builder.AddConnectionString($"IdentityConnection{_modePrefix}");

#if OUTER_DATA
        IResourceBuilder<DotnetProjectResource> apiBreezRuService = builder.AddDotnetProject("apibreezrueservice","../../micro-services/outer/ApiBreezRuService/ApiBreezRuService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"ApiBreezRuConnection{_modePrefix}"))
            ;

        IResourceBuilder<DotnetProjectResource> apiDaichiBusinessService = builder.AddDotnetProject("apidaichibusinesseservice","../../micro-services/outer/ApiDaichiBusinessService/ApiDaichiBusinessService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"ApiDaichiBusinessConnection{_modePrefix}"))
            ;

        IResourceBuilder<DotnetProjectResource> apiRusklimatComService = builder.AddDotnetProject("apirusklimatcomeservice","../../micro-services/outer/ApiRusklimatComService/ApiRusklimatComService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"ApiRusklimatComConnection{_modePrefix}"))
            ;

        IResourceBuilder<DotnetProjectResource> feedsHaierProffRuService = builder.AddDotnetProject("feedshaierproffrueservice","../../micro-services/outer/FeedsHaierProffRuService/FeedsHaierProffRuService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"FeedsHaierProffRuConnection{_modePrefix}"))
            ;
#endif

        IResourceBuilder<DotnetProjectResource> realtimeService = builder.AddDotnetProject("realtimeservice", "../../micro-services/RealtimeService/RealtimeService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"RealtimeConnection{_modePrefix}"))
            ;

        IResourceBuilder<DotnetProjectResource> indexingService = builder.AddDotnetProject("indexingservice", "../../micro-services/IndexingService/IndexingService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"IndexingServiceConnection{_modePrefix}"))

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> kladrService = builder.AddDotnetProject("kladreservice", "../../micro-services/KladrService/KladrService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"KladrConnection{_modePrefix}"))

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> firebaseService = builder.AddDotnetProject("firebaseeservice", "../../micro-services/FirebaseService/FirebaseService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment("GOOGLE_APPLICATION_CREDENTIALS", Environment.GetEnvironmentVariable("GOOGLE_APPLICATION_CREDENTIALS"))
            .WithReference(builder.AddConnectionString($"FirebaseConnection{_modePrefix}"))

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> apiRestService = builder.AddDotnetProject("apirestservice", "../../micro-services/ApiRestService/ApiRestService.csproj")
            .WithReference(redisConnectionStr)
            .WithEnvironment(act => apiAccessConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> commerceService = builder.AddDotnetProject("commerceservice", "../../micro-services/CommerceService/CommerceService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"CommerceConnection{_modePrefix}"))
            .WithReference(redisConnectionStr)

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> bankService = builder.AddDotnetProject("bankservice", "../../micro-services/BankService/BankService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"BankConnection{_modePrefix}"))
            .WithReference(redisConnectionStr)

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> identityService = builder.AddDotnetProject("identityservice", "../../micro-services/IdentityService/IdentityService.csproj")
            .WithReference(identityConnectionStr)
            .WithReference(redisConnectionStr)
            .WithEnvironment(act => smtpConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        IResourceBuilder<DotnetProjectResource> helpdeskService = builder.AddDotnetProject("helpdeskservice", "../../micro-services/HelpDeskService/HelpdeskService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"HelpDeskConnection{_modePrefix}"))
            .WithReference(redisConnectionStr)

            .WithReference(realtimeService)
            .WaitFor(realtimeService)
            ;

        //
        IResourceBuilder<DotnetProjectResource> webService = builder.AddDotnetProject("blankblazorapp", "../../BlankBlazorApp/BlankBlazorApp/BlankBlazorApp.csproj")
            .WithReference(realtimeService)
            .WaitFor(realtimeService)

            .WithReference(indexingService)
            .WaitFor(indexingService)

            //.WithReference(storageService)
            //.WaitFor(storageService)

            .WithReference(helpdeskService)
            .WaitFor(helpdeskService)

            //.WithReference(telegramBotService)
            //.WaitFor(telegramBotService)

            .WithReference(identityService)
            .WaitFor(identityService)

            //.WithHttpEndpoint(port: 5066)
            .WithExternalHttpEndpoints()

            .WithReference(builder.AddConnectionString($"MainConnection{_modePrefix}"))
            .WithReference(identityConnectionStr)

            .WithReference(apiRestService)
            .WaitFor(apiRestService)

            .WithReference(commerceService)
            .WaitFor(commerceService)

            .WithReference(bankService)
            .WaitFor(bankService)

            //.WithReference(constructorService)
            //.WaitFor(constructorService)

            .WithReference(kladrService)
            .WaitFor(kladrService)

            .WithReference(firebaseService)
            .WaitFor(firebaseService)
# if OUTER_DATA
            .WithReference(apiBreezRuService)
            .WaitFor(apiBreezRuService)

            .WithReference(apiDaichiBusinessService)
            .WaitFor(apiDaichiBusinessService)

            .WithReference(apiRusklimatComService)
            .WaitFor(apiRusklimatComService)

            .WithReference(feedsHaierProffRuService)
            .WaitFor(feedsHaierProffRuService)
#endif
        ;

        IResourceBuilder<DotnetProjectResource> storageService = builder.AddDotnetProject("storageservice", "../../micro-services/StorageService/StorageService.csproj")
            .WithReference(builder.AddConnectionString($"NlogsConnection{_modePrefix}"))
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment(act => mongoConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithReference(builder.AddConnectionString($"CloudParametersConnection{_modePrefix}"))

            .WithReference(webService)
            .WaitFor(webService)
            ;

        IResourceBuilder<DotnetProjectResource> telegramBotService = builder.AddDotnetProject("telegrambotpolling", "../../micro-services/TelegramBotService/TelegramBotService.csproj")
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))
            .WithEnvironment($"{BotConfiguration.Configuration}:{nameof(BotConfiguration.BotToken)}", builder.Configuration[$"{BotConfiguration.Configuration}:{nameof(BotConfiguration.BotToken)}"])
            .WithReference(builder.AddConnectionString($"TelegramBotConnection{_modePrefix}"))

            .WithReference(webService)
            .WaitFor(webService)
            ;

        IResourceBuilder<DotnetProjectResource> constructorService = builder.AddDotnetProject("constructorservice", "../../micro-services/ConstructorService/ConstructorService.csproj")
            .WithReference(builder.AddConnectionString($"ConstructorConnection{_modePrefix}"))
            .WithEnvironment(act => rabbitConfig.ForEach(x => act.EnvironmentVariables.Add(x.Key, x.Value ?? "")))

            .WithReference(webService)
            .WaitFor(webService)
            ;

        builder.Build().Run();
    }
}