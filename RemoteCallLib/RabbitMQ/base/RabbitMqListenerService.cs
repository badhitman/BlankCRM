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
    readonly RabbitMQ.Client.ConnectionFactory factoryConnection;
    readonly ILogger<RabbitMqListenerService<TQueue, TRequest, TResponse>> LoggerRepo;
    readonly IServiceProvider _servicesProvider;
    IConnection? _connection;
    IChannel _channel = default!;
    IMQStandardClientExtRPC _mqttRepo;
    /// <summary>
    /// Параметры ответной очереди
    /// </summary>

    readonly IOptions<RabbitMQConfigModel> rabbitConf;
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
    public string QueueName { get { _queueName ??= TQueue.QueueName.Replace("\\", "/"); return _queueName; } }

    /// <inheritdoc/>
    public RabbitMqListenerService(
        RabbitMQ.Client.ConnectionFactory _factoryConnection,
        IServiceProvider servicesProvider,
        IMQStandardClientExtRPC mqttRepo,
        IOptions<RabbitMQConfigModel> _rabbitConf,
        ILogger<RabbitMqListenerService<TQueue, TRequest, TResponse>> loggerRepo)
    {
        factoryConnection = _factoryConnection;
        _mqttRepo = mqttRepo;
        rabbitConf = _rabbitConf;
        LoggerRepo = loggerRepo;
        _servicesProvider = servicesProvider;
        if (QueueListenerArguments is null)
        {
            QueueListenerArguments = new() { { "x-queue-type", "quorum" } };

            if (rabbitConf.Value.ListenerMessageTTL.HasValue && rabbitConf.Value.ListenerMessageTTL.Value > 0)
                QueueListenerArguments.Add("x-message-ttl", rabbitConf.Value.ListenerMessageTTL.Value);

            if (rabbitConf.Value.ListenerConsumerTimeout.HasValue && rabbitConf.Value.ListenerConsumerTimeout.Value > 0)
                QueueListenerArguments.Add("x-consumer-timeout", rabbitConf.Value.ListenerConsumerTimeout.Value);
        }

        LoggerRepo.LogTrace($"factory: host:{rabbitConf.Value.HostName}; username:{rabbitConf.Value.UserName};");
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using IServiceScope scope = _servicesProvider.CreateScope();
        IResponseReceive<TRequest?, TResponse> receiveService = scope.ServiceProvider.GetServices<IResponseReceive<TRequest?, TResponse>>().First(o => o.GetType() == QueueType);
        _connection ??= await factoryConnection.CreateConnectionAsync(stoppingToken);

        if (!_connection.IsOpen)
        {
            await _connection.DisposeAsync();
            _connection = await factoryConnection.CreateConnectionAsync(stoppingToken);
        }

        _channel = await _connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await _channel.QueueDeclareAsync(queue: QueueName, durable: true, exclusive: false, autoDelete: false, arguments: QueueListenerArguments!, cancellationToken: stoppingToken);
        await _channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken: stoppingToken);

        stoppingToken.ThrowIfCancellationRequested();
        TResponseMQModel<TResponse> answer = new()
        {
            StartedServer = DateTime.UtcNow,
        };
        AsyncEventingBasicConsumer consumer = new(_channel);
        consumer.ReceivedAsync += async (ch, ea) =>
        {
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
                    //
                    await _mqttRepo.MqRemoteSendAsync(ea.BasicProperties.ReplyTo, jsonRawAnswer);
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
        answer = new() { StartedServer = DateTime.UtcNow, };
        // await _channel.DisposeAsync();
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