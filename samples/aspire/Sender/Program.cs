using Azure.Messaging.ServiceBus;

await using var client = new ServiceBusClient(Environment.GetEnvironmentVariable("SERVICEBLOOD_CONNECTION")
    ?? throw new InvalidOperationException("Start the sender through AppHost."));
await using var sender = client.CreateSender("orders");

using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
do
{
    var message = new ServiceBusMessage($"Order created at {DateTimeOffset.UtcNow:O}")
    {
        MessageId = Guid.NewGuid().ToString("N")
    };
    await sender.SendMessageAsync(message);
    Console.WriteLine($"Sent {message.MessageId}: {message.Body}");
} while (await timer.WaitForNextTickAsync());
