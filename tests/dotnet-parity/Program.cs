using Azure.Messaging.ServiceBus;
using System.Net;
using System.Transactions;

var host = "127.0.0.1"; var port = 5672; int? healthPort = null; var suite = "all";
try
{
    for (var i = 0; i < args.Length; i++)
    {
        var option = args[i];
        if (++i >= args.Length) throw new ArgumentException($"Missing value for {option}");
        var value = args[i];
        switch (option)
        {
            case "--host": host = value; break;
            case "--amqp-port": port = int.Parse(value); break;
            case "--health-port": healthPort = int.Parse(value); break;
            case "--suite": suite = value; break;
            default: throw new ArgumentException($"Unknown option {option}");
        }
    }
    if (host != "127.0.0.1" && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Host must be 127.0.0.1 or localhost.");
    if (port is < 1 or > 65535 || healthPort is < 1 or > 65535) throw new ArgumentException("Ports must be between 1 and 65535.");
    if (suite is not ("all" or "core" or "batch" or "topics" or "management" or "ttl" or "dedup" or "forward" or "sessions" or "transactions" or "health")) throw new ArgumentException("Unknown suite: " + suite);
    if (suite == "health" && healthPort is null) throw new ArgumentException("--health-port is required for health.");
}
catch (Exception e) { Console.Error.WriteLine(e.Message); return 2; }

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
var ct = timeout.Token;
var connection = $"Endpoint=sb://{host}:{port};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";
ServiceBusClient client = null!;
var failed = 0;
var tests = new (string Name, Func<Task> Run)[] { ("core", Core), ("batch", Batch), ("topics", Topics), ("management", Management), ("ttl", Ttl), ("dedup", Dedup), ("forward", Forward), ("sessions", Sessions), ("transactions", Transactions), ("health", Health) };
foreach (var (name, run) in tests)
{
    if (suite != "all" && suite != name) continue;
    if (name == "health" && healthPort is null) { Console.WriteLine("SKIP health: --health-port not supplied"); continue; }
    await using var current = new ServiceBusClient(connection, new ServiceBusClientOptions { EnableCrossEntityTransactions = name == "transactions", RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(10) } });
    client = current;
    try { await run(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.GetType().Name}: {ex.Message}"); }
}
return failed == 0 ? 0 : 1;

void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
string Id() => Guid.NewGuid().ToString("N");
ServiceBusMessage Message(string id) => new(id) { MessageId = id };
ServiceBusReceiver Receiver(string queue, SubQueue sub = SubQueue.None, ServiceBusReceiveMode mode = ServiceBusReceiveMode.PeekLock) => client.CreateReceiver(queue, new ServiceBusReceiverOptions { SubQueue = sub, ReceiveMode = mode });
async Task<ServiceBusReceivedMessage> Get(ServiceBusReceiver receiver, string context, int seconds = 6) => await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(seconds), ct) ?? throw new InvalidOperationException("No message: " + context);
async Task Empty(ServiceBusReceiver receiver, string context, int seconds = 2) => Check(await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(seconds), ct) is null, "Unexpected message: " + context);
async Task Core()
{
    await using var s = client.CreateSender("orders");
    await using var r = Receiver("orders");
    var id = Id(); var m = Message(id); m.Subject = "subject"; m.ContentType = "application/json"; m.CorrelationId = "correlation"; m.ReplyTo = "reply"; m.To = "destination"; m.PartitionKey = "partition";
    m.ApplicationProperties["bool"] = true; m.ApplicationProperties["int"] = 42; m.ApplicationProperties["string"] = "value";
    await s.SendMessageAsync(m, ct); var got = await Get(r, "properties");
    Check(got.MessageId == id && got.Body.ToString() == id && got.Subject == m.Subject && got.ContentType == m.ContentType && got.CorrelationId == m.CorrelationId && got.ReplyTo == m.ReplyTo && got.To == m.To && got.PartitionKey == m.PartitionKey && (bool)got.ApplicationProperties["bool"] && Convert.ToInt32(got.ApplicationProperties["int"]) == 42 && (string)got.ApplicationProperties["string"] == "value", "Message properties differ");
    await r.AbandonMessageAsync(got, cancellationToken: ct); got = await Get(r, "abandoned"); Check(got.MessageId == id && got.DeliveryCount == 2, "Abandon did not redeliver with count 2"); await r.CompleteMessageAsync(got, ct);
    var dead = Id(); await s.SendMessageAsync(Message(dead), ct); got = await Get(r, "dead letter"); Check(got.MessageId == dead, "Wrong message for dead letter"); await r.DeadLetterMessageAsync(got, "test-reason", "test-description", ct);
    await using (var dlq = Receiver("orders", SubQueue.DeadLetter)) { got = await Get(dlq, "dead letter queue"); Check(got.MessageId == dead && got.DeadLetterReason == "test-reason", "Dead letter differs"); await dlq.CompleteMessageAsync(got, ct); }
    var exhausted = Id(); await s.SendMessageAsync(Message(exhausted), ct);
    for (var n = 1; n <= 3; n++) { got = await Get(r, "delivery count"); Check(got.MessageId == exhausted && got.DeliveryCount == n, "Unexpected delivery count"); await r.AbandonMessageAsync(got, cancellationToken: ct); }
    await using (var dlq = Receiver("orders", SubQueue.DeadLetter)) { got = await Get(dlq, "exhausted DLQ"); Check(got.MessageId == exhausted, "Wrong exhausted message"); await dlq.CompleteMessageAsync(got, ct); }
    var delete = Id(); await s.SendMessageAsync(Message(delete), ct);
    await using var rd = Receiver("orders", mode: ServiceBusReceiveMode.ReceiveAndDelete); got = await Get(rd, "receive and delete"); Check(got.MessageId == delete, "Wrong receive-and-delete message"); await Empty(rd, "receive and delete");
}
async Task Batch()
{
    await using var s = client.CreateSender("orders"); await using var r = Receiver("orders");
    using var b = await s.CreateMessageBatchAsync(ct); var ids = Enumerable.Range(0, 5).Select(_ => Id()).ToHashSet();
    foreach (var id in ids) Check(b.TryAddMessage(Message(id)), "Could not add to batch"); await s.SendMessagesAsync(b, ct);
    for (var i = 0; i < 5; i++) { var m = await Get(r, "batch"); Check(ids.Remove(m.MessageId), "Unexpected batch message"); await r.CompleteMessageAsync(m, ct); }
    var bytes = new byte[128 * 1024]; new Random(42).NextBytes(bytes); var large = new ServiceBusMessage(new BinaryData(bytes)) { MessageId = Id() }; await s.SendMessageAsync(large, ct);
    var got = await Get(r, "large payload"); Check(got.MessageId == large.MessageId && got.Body.ToArray().SequenceEqual(bytes), "Large payload differs"); await r.CompleteMessageAsync(got, ct);
}
async Task Topics()
{
    await using var s = client.CreateSender("events");
    var cases = new[] { ("west", 2, "order-created", "application/json"), ("east", 3, "other", "text/plain"), ("north", 1, "other", "text/plain") };
    var ids = new List<string>(); foreach (var (region, priority, subject, type) in cases) { var id = Id(); ids.Add(id); var m = Message(id); m.Subject = subject; m.ContentType = type; m.ApplicationProperties["region"] = region; m.ApplicationProperties["priority"] = priority; await s.SendMessageAsync(m, ct); }
    foreach (var (sub, expected) in new[] { ("sub-all", new[] { ids[0], ids[1], ids[2] }), ("sub-corr", new[] { ids[0] }), ("sub-sql", new[] { ids[0], ids[1] }) })
    {
        await using var r = client.CreateReceiver("events", sub); var remaining = expected.ToHashSet();
        for (var i = 0; i < expected.Length; i++) { var m = await Get(r, sub); Check(remaining.Remove(m.MessageId), $"Unexpected {sub} message {m.MessageId}"); if (sub == "sub-sql") Check(m.ApplicationProperties.TryGetValue("routed", out var v) && (string)v == "sql", "SQL action missing"); await r.CompleteMessageAsync(m, ct); }
        await Empty(r, sub + " filtering");
    }
}
async Task Management()
{
    await using var s = client.CreateSender("orders"); await using var r = Receiver("orders"); var id = Id(); await s.SendMessageAsync(Message(id), ct);
    var peek = await r.PeekMessagesAsync(10, cancellationToken: ct); Check(peek.Any(x => x.MessageId == id), "Peek missing message"); var m = await Get(r, "renew"); Check(m.MessageId == id, "Wrong renewal message");
    var original = m.LockedUntil; await Task.Delay(2000, ct); await r.RenewMessageLockAsync(m, ct); var delay = original - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1); if (delay > TimeSpan.Zero) await Task.Delay(delay, ct); await r.CompleteMessageAsync(m, ct);
    id = Id(); await s.SendMessageAsync(Message(id), ct); m = await Get(r, "defer"); var seq = m.SequenceNumber; await r.DeferMessageAsync(m, cancellationToken: ct); m = await r.ReceiveDeferredMessageAsync(seq, ct); Check(m is not null && m.MessageId == id, "Deferred message differs"); await r.CompleteMessageAsync(m!, ct);
    id = Id(); await s.ScheduleMessageAsync(Message(id), DateTimeOffset.UtcNow.AddSeconds(3), ct); await Empty(r, "scheduled too early", 1);
    // Dispose timed-out links before receiving again: some brokers retain unused credit.
    await r.CloseAsync(ct); await using var after = Receiver("orders"); m = await Get(after, "scheduled", 7); Check(m.MessageId == id, "Wrong scheduled message"); await after.CompleteMessageAsync(m, ct);
    id = Id(); seq = await s.ScheduleMessageAsync(Message(id), DateTimeOffset.UtcNow.AddSeconds(3), ct); await s.CancelScheduledMessageAsync(seq, ct); await Task.Delay(4000, ct); await Empty(after, "cancelled scheduled message");
}
async Task Ttl()
{
    foreach (var (queue, dead) in new[] { ("ttl-drop", false), ("ttl-dlq", true) })
    {
        await using var s = client.CreateSender(queue); var id = Id(); await s.SendMessageAsync(Message(id), ct); await Task.Delay(3500, ct);
        await using (var r = Receiver(queue)) await Empty(r, queue + " expired");
        if (dead) { await using var dlq = Receiver(queue, SubQueue.DeadLetter); var m = await Get(dlq, "expired DLQ"); Check(m.MessageId == id, "Wrong expired DLQ message"); await dlq.CompleteMessageAsync(m, ct); }
    }
}
async Task Dedup()
{
    await using var s = client.CreateSender("dedup-q"); await using var r = Receiver("dedup-q"); var id = Id(); var other = Id(); await s.SendMessageAsync(Message(id), ct); await s.SendMessageAsync(Message(id), ct); await s.SendMessageAsync(Message(other), ct);
    var ids = new HashSet<string> { id, other }; for (var i = 0; i < 2; i++) { var m = await Get(r, "dedup"); Check(ids.Remove(m.MessageId), "Duplicate or unexpected ID"); await r.CompleteMessageAsync(m, ct); } await Empty(r, "duplicate");
}
async Task Forward()
{
    await using (var s = client.CreateSender("forward-src")) { var id = Id(); await s.SendMessageAsync(Message(id), ct); await using var r = Receiver("forward-dst"); var m = await Get(r, "forward"); Check(m.MessageId == id, "Forwarded message differs"); await r.CompleteMessageAsync(m, ct); }
    await using (var s = client.CreateSender("forward-dlq-src")) { var id = Id(); await s.SendMessageAsync(Message(id), ct); await using var source = Receiver("forward-dlq-src"); var m = await Get(source, "forward dead letter source"); Check(m.MessageId == id, "Wrong source message"); await source.DeadLetterMessageAsync(m, cancellationToken: ct); await using var dest = Receiver("forward-dlq-dst"); m = await Get(dest, "forward dead letter destination"); Check(m.MessageId == id, "Wrong forwarded dead letter"); await dest.CompleteMessageAsync(m, ct); }
}
async Task Sessions()
{
    await using var s = client.CreateSender("session-q"); var ids = new[] { Id(), Id(), Id() }; for (var i = 0; i < ids.Length; i++) { var m = Message(ids[i]); m.SessionId = i < 2 ? "session-a" : "session-b"; await s.SendMessageAsync(m, ct); }
    await using (var r = await client.AcceptSessionAsync("session-q", "session-a", cancellationToken: ct)) { for (var i = 0; i < 2; i++) { var m = await Get(r, "session a"); Check(m.MessageId == ids[i] && m.SessionId == "session-a", "Session FIFO differs"); await r.CompleteMessageAsync(m, ct); } await r.SetSessionStateAsync(BinaryData.FromString("state"), ct); var state = await r.GetSessionStateAsync(ct); Check(state?.ToString() == "state", "Session state differs"); await r.SetSessionStateAsync(null, ct); }
    await using var next = await client.AcceptNextSessionAsync("session-q", cancellationToken: ct); Check(next.SessionId == "session-b", "Wrong next session"); var b = await Get(next, "session b"); Check(b.MessageId == ids[2], "Wrong session b message"); await next.CompleteMessageAsync(b, ct);
}
async Task Transactions()
{
    await using var s = client.CreateSender("orders"); await using var r = Receiver("orders"); var ids = new[] { Id(), Id() };
    using (var tx = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
    {
        await s.SendMessageAsync(Message(ids[0]), ct); await s.SendMessageAsync(Message(ids[1]), ct);
        using (var suppressed = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled))
        {
            await using var observer = new ServiceBusClient(connection, new ServiceBusClientOptions { RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(10) } });
            await using var observerReceiver = observer.CreateReceiver("orders");
            await Empty(observerReceiver, "uncommitted sends", 2);
            suppressed.Complete();
        }
        tx.Complete();
    }
    foreach (var id in ids) { var m = await Get(r, "transaction commit"); Check(m.MessageId == id, "Committed message differs"); await r.CompleteMessageAsync(m, ct); }
    var original = Id(); var rolledBack = Id(); await s.SendMessageAsync(Message(original), ct); var held = await Get(r, "transaction rollback"); Check(held.MessageId == original, "Wrong rollback message");
    using (var tx = new TransactionScope(TransactionScopeAsyncFlowOption.Enabled)) { await r.CompleteMessageAsync(held, ct); await s.SendMessageAsync(Message(rolledBack), ct); }
    // An unsettled lock can be abandoned after rollback; this makes redelivery deterministic.
    await r.AbandonMessageAsync(held, cancellationToken: ct); var redelivered = await Get(r, "rolled back settlement"); Check(redelivered.MessageId == original, "Rollback did not restore original"); await r.CompleteMessageAsync(redelivered, ct); await Empty(r, "rolled back send");
}
async Task Health()
{
    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) }; using var response = await http.GetAsync($"http://{host}:{healthPort}/health", ct); Check(response.StatusCode == HttpStatusCode.OK, $"Health returned {(int)response.StatusCode}");
}
