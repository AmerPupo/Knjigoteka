using Microsoft.Extensions.Configuration;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System;
using System.Text;

public class AvailabilityAlertEmailConsumer
{
    private readonly IModel _channel;
    private readonly EmailService _emailService;
    private readonly string _queueName;

    public AvailabilityAlertEmailConsumer(IConfiguration configuration, EmailService emailService)
    {
        _emailService = emailService;

        // Read everything from IConfiguration
        var host = configuration["RABBITMQ_HOST"] ?? "localhost";
        var user = configuration["RABBITMQ_USERNAME"] ?? "guest";
        var pass = configuration["RABBITMQ_PASSWORD"] ?? "guest";
        var port = int.Parse(configuration["RABBITMQ_PORT"] ?? "5672");
        _queueName = configuration["RABBITMQ_QUEUE"] ?? throw new InvalidOperationException("RABBITMQ_QUEUE is not set");

        // Set up the connection
        var factory = new ConnectionFactory
        {
            HostName = host,
            UserName = user,
            Password = pass,
            Port = port,
            DispatchConsumersAsync = false
        };
        var connection = factory.CreateConnection();
        _channel = connection.CreateModel();

        // Declare the queue
        _channel.QueueDeclare(
            queue: _queueName,
            durable: false,
            exclusive: false,
            autoDelete: false,
            arguments: null
        );
    }

    public void Start()
    {
        var consumer = new EventingBasicConsumer(_channel);
        consumer.Received += (model, ea) =>
        {
            var email = Encoding.UTF8.GetString(ea.Body.ToArray());
            Console.WriteLine($"[x] Received email to notify: {email}");

            if (string.IsNullOrWhiteSpace(email))
                return;

            var subject = "Notice: your book is available";
            var bodyText = "The book has just been restocked and is now available to buy or borrow.";

            try
            {
                _emailService.SendEmail(email, subject, bodyText);
                Console.WriteLine($"[v] Email sent to {email}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[!] Failed to send email to {email}: {ex.Message}");
            }
        };

        _channel.BasicConsume(
            queue: _queueName,
            autoAck: true,
            consumer: consumer
        );

        Console.WriteLine($"[>] Listening on queue '{_queueName}'...");
    }
}