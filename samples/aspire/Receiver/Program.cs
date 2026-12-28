using Azure.Messaging.ServiceBus;

await using var client = new ServiceBusClient(Environment.GetEnvironmentVariable("SERVICEBLOOD_CONNECTION")
    ?? throw new InvalidOperationException("Start the receiver through AppHost."));
await using var receiver = client.CreateReceiver("orders");

await foreach (var message in receiver.ReceiveMessagesAsync())
{
    await receiver.CompleteMessageAsync(message);
    Console.WriteLine($"Received and completed {message.MessageId}: {message.Body}");
}
