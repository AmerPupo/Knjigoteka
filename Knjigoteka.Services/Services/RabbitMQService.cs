using System.Text;
using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using Knjigoteka.Services.Interfaces;

namespace Knjigoteka.Services.Services
{
    public class RabbitMQService : IRabbitMQService, IDisposable
    {
        private readonly ConnectionFactory? _factory;
        private IConnection? _connection;
        private bool _disposed = false;
        private readonly RabbitMQ.Client.IModel? channel;
        private readonly string _queueName = Environment.GetEnvironmentVariable("RABBITMQ_QUEUE") ?? "mailqueue";

        public RabbitMQService(IConfiguration configuration)
        {
            var host = configuration["RABBITMQ_HOST"];
            if (string.IsNullOrEmpty(host))
                return; // no queue here: the online API has none until QStash (#15)

            var username = Environment.GetEnvironmentVariable("RABBITMQ_USERNAME") ?? "guest";
            var password = Environment.GetEnvironmentVariable("RABBITMQ_PASSWORD") ?? "guest";
            var port = int.TryParse(Environment.GetEnvironmentVariable("RABBITMQ_PORT"), out var p) ? p : 5672;

            _factory = new ConnectionFactory()
            {
                HostName = host,
                UserName = username,
                Password = password,
                Port = port,
                AutomaticRecoveryEnabled = true,           // auto reconnect
                NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
                TopologyRecoveryEnabled = true
            };

            // retry logic
            const int maxRetries = 20;
            for (int i = 1; i <= maxRetries; i++)
            {
                try
                {
                    _connection = _factory.CreateConnection();
                    Console.WriteLine("RabbitMQ connection established.");
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"RabbitMQ not ready, attempt {i}/{maxRetries}: {ex.Message}");
                    if (i == maxRetries)
                        throw; // give up after the last attempt
                    Thread.Sleep(3000); // wait 3 seconds before the next attempt
                }
            }

            channel = _connection!.CreateModel();

            channel.QueueDeclare(
                queue: _queueName,
                durable: false,
                exclusive: false,
                autoDelete: false,
                arguments: null);
        }

        public bool Publish(string message)
        {
            if (channel == null)
                return false;

            channel.BasicPublish(
                exchange: "",
                routingKey: _queueName,
                basicProperties: null,
                body: Encoding.UTF8.GetBytes(message));
            Console.WriteLine($"[RabbitMQ] Published payload='{message}' to queue='{_queueName}'");
            return true;
        }


        public void Dispose()
        {
            if (_disposed)
                return;

            _connection?.Dispose();
            _disposed = true;
        }
    }
}