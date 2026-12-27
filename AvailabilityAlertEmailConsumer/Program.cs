using Microsoft.Extensions.Configuration;
using DotNetEnv;
class Program
{
    static void Main(string[] args)
    {
        Env.Load();
        var configuration = new ConfigurationBuilder()
           .AddEnvironmentVariables()
           .Build();



        var emailService = new EmailService(configuration);

        var alertEmailConsumer = new AvailabilityAlertEmailConsumer(configuration, emailService);
        alertEmailConsumer.Start();             // starts listening
        Console.WriteLine("Availability alert email consumer started");
        Thread.Sleep(Timeout.Infinite);



    }
}