using RemoteCallLib;
using SharedLib;
using System.Text;

namespace LdapService;

public class Program
{
    public static async Task Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var builder = Host.CreateApplicationBuilder(args);
        builder.Services.AddHostedService<Worker>();

        builder.Services
            .AddScoped<IIndexingServive, IndexingTransmissionRabbit>()
            .AddScoped<IHistoryIndexing, HistoryTransmissionRabbit>()
            .AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            //.AddSingleton<ITraceRabbitActionsServiceTransmission, TraceRabbitActionsTransmission>()
            ;

        IHost host = builder.Build();

        await host.Services
            .GetRequiredService<ConnectionWrapperRabbitMQ>()
            .GetSingletonConnection();

        host.Run();
    }
}