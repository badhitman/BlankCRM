////////////////////////////////////////////////
// © https://github.com/badhitman - @FakeGov
////////////////////////////////////////////////

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SharedLib;
using System.Text;
#if !DEBUG
using System.Text.Json.Serialization;
using System.Text.Json;
#endif

namespace RemoteCallLib;

/// <summary>
/// Обработчик входящих запросов
/// </summary>
/// <typeparam name="TQueue">Очередь</typeparam>
/// <typeparam name="TRequest">Запрос</typeparam>
/// <typeparam name="TResponse">Ответ</typeparam>
public class RabbitMqListenerService<TQueue, TRequest, TResponse>
    : BackgroundService
    where TQueue : IResponseReceive<TRequest?, TResponse>
    where TResponse : new()
{
    readonly ConnectionFactory FactoryConnectionRepo;
    readonly ILogger<RabbitMqListenerService<TQueue, TRequest, TResponse>> LoggerRepo;
    readonly IServiceProvider ServicesProviderRepo;
    IConnection _connection = default!;
    IChannel _channel = default!;
    IMQStandardClientExtRPC MQTTRepo;
    /// <summary>
    /// Параметры ответной очереди
    /// </summary>

    readonly IOptions<RabbitMQConfigModel> RabbitConfig;
    static Dictionary<string, object>? QueueListenerArguments;

    Type? _queueType;
    /// <summary>
    /// Queue type
    /// </summary>
    Type QueueType { get { _queueType ??= typeof(TQueue); return _queueType; } }

    string? _queueName;
    /// <summary>
    /// Имя очереди MQ
    /// </summary>
    public string QueueName
    {
        get
        {
            _queueName ??= TQueue.QueueName.Replace("\\", "/");
            return _queueName;
        }
    }

    /// <inheritdoc/>
    public RabbitMqListenerService(
        ConnectionFactory factoryConnection,
        IServiceProvider servicesProvider,
        IMQStandardClientExtRPC mqttRepo,
        IOptions<RabbitMQConfigModel> rabbitConf,
        ILogger<RabbitMqListenerService<TQueue, TRequest, TResponse>> loggerRepo)
    {
        FactoryConnectionRepo = factoryConnection;
        MQTTRepo = mqttRepo;
        RabbitConfig = rabbitConf;
        LoggerRepo = loggerRepo;
        ServicesProviderRepo = servicesProvider;
        if (QueueListenerArguments is null)
        {
            QueueListenerArguments = new() { { "x-queue-type", "quorum" } };

            if (RabbitConfig.Value.ListenerMessageTTL.HasValue && RabbitConfig.Value.ListenerMessageTTL.Value > 0)
                QueueListenerArguments.Add("x-message-ttl", RabbitConfig.Value.ListenerMessageTTL.Value);

            if (RabbitConfig.Value.ListenerConsumerTimeout.HasValue && RabbitConfig.Value.ListenerConsumerTimeout.Value > 0)
                QueueListenerArguments.Add("x-consumer-timeout", RabbitConfig.Value.ListenerConsumerTimeout.Value);
        }

        LoggerRepo.LogTrace($"factory: host:{RabbitConfig.Value.HostName}; username:{RabbitConfig.Value.UserName};");
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _connection ??= await FactoryConnectionRepo.CreateConnectionAsync(stoppingToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await _channel.QueueDeclareAsync(queue: QueueName, durable: true, exclusive: false, autoDelete: false, arguments: QueueListenerArguments!, cancellationToken: stoppingToken);
        //await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

        using IServiceScope scope = ServicesProviderRepo.CreateScope();
        IResponseReceive<TRequest?, TResponse> receiveService = scope.ServiceProvider.GetServices<IResponseReceive<TRequest?, TResponse>>().First(o => o.GetType() == QueueType);

        stoppingToken.ThrowIfCancellationRequested();
        TResponseMQModel<TResponse> answer;
        AsyncEventingBasicConsumer consumer = new(_channel);
        consumer.ReceivedAsync += async (ch, ea) =>
        {
            answer = new() { StartedServer = DateTime.UtcNow };
            TRequest? sr;
            BasicProperties properties = new()
            {
                CorrelationId = ea.BasicProperties.CorrelationId
            };
#if DEBUG
            string content = Encoding.UTF8.GetString(ea.Body.ToArray()).Trim();
            try
            {
                sr = content.Equals("null", StringComparison.OrdinalIgnoreCase)
                ? default
                : JsonConvert.DeserializeObject<TRequest?>(content);

                answer.Response = await receiveService.ResponseHandleActionAsync(sr, stoppingToken);
            }
            catch (Exception ex)
            {
                answer.Messages.InjectException(ex);
                LoggerRepo.LogError(ex, $"Ошибка выполнения удалённой команды: {QueueName}");
            }

            answer.FinalizedServer = DateTime.UtcNow;

            if (!string.IsNullOrWhiteSpace(ea.BasicProperties.ReplyTo))
            {
                try
                {
                    string jsonRawAnswer = JsonConvert.SerializeObject(answer, Formatting.Indented, GlobalStaticConstants.JsonSerializerSettings);
                    await MQTTRepo.MqRemoteSendAsync(ea.BasicProperties.ReplyTo, jsonRawAnswer);
                }
                catch (Exception ex)
                {
                    LoggerRepo.LogError(ex, "bus answer error");
                    ResponseBaseModel _rbm = new();
                    _rbm.Messages.InjectException(ex);
                    await _channel.BasicPublishAsync(exchange: "", routingKey: ea.BasicProperties.ReplyTo, mandatory: true, basicProperties: properties, body: Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(_rbm)), cancellationToken: stoppingToken);
                }
                finally
                {
                    await _channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken: stoppingToken);
                }
            }
            else
            {
                await _channel.BasicAckAsync(ea.DeliveryTag, false, cancellationToken: stoppingToken);
            }
#else
            try
            {
                sr = System.Text.Json.JsonSerializer.Deserialize<TRequest?>(ea.Body.ToArray());
                answer.Response = await receiveService.ResponseHandleActionAsync(sr);
            }
            catch (Exception ex)
            {
                answer.Messages.InjectException(ex);
                LoggerRepo.LogError(ex, $"Ошибка выполнения удалённой команды: {QueueName}");
            }
            answer.FinalizedServer = DateTime.UtcNow;
            if (!string.IsNullOrWhiteSpace(ea.BasicProperties.ReplyTo))
            {
                try
                {
                    await _channel.BasicPublishAsync(exchange: "", routingKey: ea.BasicProperties.ReplyTo, mandatory: true, basicProperties: properties, body: System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(answer), cancellationToken: stoppingToken);
                }
                finally
                {
                    await _channel.BasicAckAsync(ea.DeliveryTag, false);
                }
            }
            else
                await _channel.BasicAckAsync(ea.DeliveryTag, false);
#endif
        };
        LoggerRepo.LogTrace($"BasicConsume QueueName:{QueueName};");
        await _channel.BasicConsumeAsync(QueueName, false, consumer, cancellationToken: stoppingToken);
    }

    /// <inheritdoc/>
    public override void Dispose()
    {
        _channel.Dispose();
        _connection?.Dispose();
        base.Dispose();
        GC.SuppressFinalize(this);
    }
}