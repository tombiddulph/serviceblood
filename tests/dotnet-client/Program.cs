using Azure.Messaging.ServiceBus;

static int Setting(string name, int fallback, int min, int max)
{
    var value = Environment.GetEnvironmentVariable(name);
    if (value is null) return fallback;
    if (!int.TryParse(value, out var parsed) || parsed < min || parsed > max)
        throw new ArgumentException($"{name} must be between {min} and {max}.");
    return parsed;
}

var host = Environment.GetEnvironmentVariable("SB_HOST") ?? "127.0.0.1";
if (host != "127.0.0.1" && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
    throw new ArgumentException("SB_HOST must be 127.0.0.1 or localhost.");
var port = Setting("SB_PORT", 5672, 1, 65535);
var lockSeconds = Setting("SB_LOCK_SECONDS", 5, 1, 120);
var queue = Environment.GetEnvironmentVariable("SB_QUEUE") ?? "orders";
if (queue.Length is < 1 or > 100 || queue.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_'))
    throw new ArgumentException("SB_QUEUE must be a simple queue name.");
var connection = $"Endpoint=sb://{host}:{port};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(lockSeconds + 70));
var token = timeout.Token;
var body = new byte[] { 0, 1, 2, 0x7f, 0x80, 0xff };
var id = "issue-9-" + Guid.NewGuid().ToString("N");
await using var client = new ServiceBusClient(connection, new ServiceBusClientOptions
{
    TransportType = ServiceBusTransportType.AmqpTcp,
    RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(10) }
});
await using var sender = client.CreateSender(queue);
await using var receiver = client.CreateReceiver(queue, new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock, PrefetchCount = 0 });
await sender.SendMessageAsync(new ServiceBusMessage(new BinaryData(body)) { MessageId = id }, token);
var received = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10), token)
    ?? throw new Exception("No message received within 10 seconds; use an empty pre-created queue.");
if (received.MessageId != id || !received.Body.ToArray().SequenceEqual(body))
    throw new Exception("Received message ID or body differs; use an empty pre-created queue.");
var lockUntil = received.LockedUntil;
var remaining = lockUntil - DateTimeOffset.UtcNow;
if (remaining <= TimeSpan.Zero || remaining > TimeSpan.FromSeconds(lockSeconds + 2))
    throw new Exception("Received lock is expired or exceeds SB_LOCK_SECONDS; configure the baseline queue to match.");
await receiver.CompleteMessageAsync(received, token);
var delay = lockUntil - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1);
if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
var redelivery = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(3), token);
if (redelivery is not null) throw new Exception("A message was received after completion and lock expiry.");
Console.WriteLine("PASS: binary body and message ID match; completed PeekLock delivery did not reappear after lock expiry.");

// Retire the timed-out receive link before testing a new message: it can retain
// unused AMQP credit, causing the SDK to release a delivery to the old receive.
await receiver.CloseAsync(token);
await using var secondReceiver = client.CreateReceiver(queue, new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock, PrefetchCount = 0 });
var secondBody = new byte[] { 0xff, 0, 0x42, 0x80, 1 };
var secondId = "issue-11-" + Guid.NewGuid().ToString("N");
await sender.SendMessageAsync(new ServiceBusMessage(new BinaryData(secondBody)) { MessageId = secondId }, token);
var firstDelivery = await secondReceiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10), token)
    ?? throw new Exception("No message received for abandonment within 10 seconds.");
void AssertDelivery(ServiceBusReceivedMessage message, int count)
{
    if (message.MessageId != secondId || !message.Body.ToArray().SequenceEqual(secondBody) || message.DeliveryCount != count)
        throw new Exception($"Unexpected message ID, body, or delivery count (expected {count}, got {message.DeliveryCount}).");
}
AssertDelivery(firstDelivery, 1);
await secondReceiver.AbandonMessageAsync(firstDelivery, cancellationToken: token);
var secondDelivery = await secondReceiver.ReceiveMessageAsync(TimeSpan.FromSeconds(10), token)
    ?? throw new Exception("Abandoned message was not redelivered within 10 seconds.");
AssertDelivery(secondDelivery, 2);
await secondReceiver.CompleteMessageAsync(secondDelivery, token);
if (await secondReceiver.ReceiveMessageAsync(TimeSpan.FromSeconds(3), token) is not null)
    throw new Exception("A message appeared after completing the redelivery.");
Console.WriteLine("PASS: abandoned binary message redelivered with delivery count 2 and did not reappear after completion.");
