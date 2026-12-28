namespace Knjigoteka.Services.Services
{
    public interface IRabbitMQService
    {
        /// <summary>False when no queue is set up: the message was not sent.</summary>
        bool Publish(string message);
    }
}
