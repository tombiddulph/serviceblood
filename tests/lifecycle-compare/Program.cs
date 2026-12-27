using System.Text.Json;
using System.Text.Json.Nodes;
using Azure.Messaging.ServiceBus;

var json = new JsonSerializerOptions { WriteIndented = true };
try
{
    if (args.Length > 0 && args[0] == "--compare")
    {
        if (args.Length != 3) throw new ArgumentException("Usage: --compare fileA.json fileB.json");
        JsonArray ReadCases(string path)
        {
            var root = JsonNode.Parse(File.ReadAllText(path)) ?? throw new ArgumentException("Empty trace.");
            if ((int?)root["schema_version"] != 1 || root["cases"] is not JsonArray cases || cases.Count == 0) throw new ArgumentException("Invalid trace schema.");
            var names = new HashSet<string>();
            foreach (var item in cases)
                if (item is not JsonObject || item["case_name"] is not JsonValue || item["steps"] is not JsonArray steps || steps.Count == 0 || !names.Add((string)item["case_name"]!)) throw new ArgumentException("Invalid or duplicate case.");
            return cases;
        }
        var a = ReadCases(args[1]); var b = ReadCases(args[2]);
        var differences = new List<(int Length, string Case, int Index, JsonNode? A, JsonNode? B)>();
        var names = a.Concat(b).Select(x => (string)x!["case_name"]!).Distinct().ToArray();
        foreach (var name in names)
        {
            var ac = a.FirstOrDefault(x => (string)x!["case_name"]! == name);
            var bc = b.FirstOrDefault(x => (string)x!["case_name"]! == name);
            if (ac is null || bc is null) { differences.Add((0, name, -1, ac, bc)); continue; }
            var aa = ac["steps"]!.AsArray(); var bb = bc["steps"]!.AsArray();
            for (var i = 0; i < Math.Max(aa.Count, bb.Count); i++)
            {
                var av = i < aa.Count ? aa[i] : null; var bv = i < bb.Count ? bb[i] : null;
                if (!JsonNode.DeepEquals(av, bv)) { differences.Add((i + 1, name, i, av, bv)); break; }
            }
        }
        if (differences.Count == 0) { Console.WriteLine("PASS: normalized traces match."); return 0; }
        var d = differences.OrderBy(x => x.Length).ThenBy(x => x.Case, StringComparer.Ordinal).First();
        var ap = a.FirstOrDefault(x => (string)x!["case_name"]! == d.Case)?["steps"]?.AsArray().Take(d.Length).ToArray();
        var bp = b.FirstOrDefault(x => (string)x!["case_name"]! == d.Case)?["steps"]?.AsArray().Take(d.Length).ToArray();
        var fields = new List<object>();
        if (d.A is JsonObject ao && d.B is JsonObject bo)
            foreach (var key in ao.Select(x => x.Key).Union(bo.Select(x => x.Key)).OrderBy(x => x, StringComparer.Ordinal))
                if (!ao.ContainsKey(key) || !bo.ContainsKey(key) || !JsonNode.DeepEquals(ao[key], bo[key])) fields.Add(new { field = key, a_present = ao.ContainsKey(key), broker_a = ao[key], b_present = bo.ContainsKey(key), broker_b = bo[key] });
        Console.WriteLine(JsonSerializer.Serialize(new { result = "DIFFERENT", case_name = d.Case, prefix_length = d.Length, step_index = d.Index, broker_a_prefix = ap, broker_b_prefix = bp, differences = fields, broker_a = d.A, broker_b = d.B }, json));
        return 1;
    }
    var options = new Dictionary<string, string>();
    for (var i = 0; i < args.Length; i += 2)
    {
        if (i + 1 >= args.Length || !args[i].StartsWith("--") || !options.TryAdd(args[i], args[i + 1])) throw new ArgumentException("Expected unique --option value pairs.");
    }
    string Opt(string key, string fallback) => options.GetValueOrDefault("--" + key, fallback);
    var allowed = new[] { "--host", "--port", "--queue", "--lock-seconds", "--max-delivery-count", "--name", "--output-json" };
    if (options.Keys.Except(allowed).Any()) throw new ArgumentException("Unknown option.");
    var host = Opt("host", "127.0.0.1");
    if (host != "127.0.0.1" && !host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Host must be localhost or 127.0.0.1.");
    int Number(string key, int fallback, int min, int max) => int.TryParse(Opt(key, fallback.ToString()), out var n) && n >= min && n <= max ? n : throw new ArgumentException($"Invalid {key}.");
    var port = Number("port", 5672, 1, 65535); var lockSeconds = Number("lock-seconds", 5, 1, 120);
    if (Number("max-delivery-count", 3, 1, 100) != 3) throw new ArgumentException("This suite requires max-delivery-count 3.");
    var queue = Opt("queue", "orders");
    if (queue.Length is < 1 or > 100 || queue.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-' && c != '_')) throw new ArgumentException("Queue must be a simple name.");
    var output = Opt("output-json", "trace.json");
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(180 + lockSeconds * 2)); var ct = deadline.Token;
    var connection = $"Endpoint=sb://{host}:{port};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";
    await using var client = new ServiceBusClient(connection, new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpTcp, RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(5) } });
    await using var sender = client.CreateSender(queue);
    var cases = new List<object>();
    foreach (var caseName in new[] { "completion", "abandonment", "lock_expiry", "dead_letter_explicit", "dead_letter_exhaustion" })
    {
        var steps = new List<Dictionary<string, object?>>(); cases.Add(new { case_name = caseName, steps });
        var body = new byte[] { 0, 1, 0x7f, 0x80, 0xff, (byte)cases.Count }; var id = Guid.NewGuid().ToString("N");
        var tokens = new Dictionary<string, string>();
        void Add(string step, params (string, object?)[] fields) { var entry = new Dictionary<string, object?> { ["step"] = step }; foreach (var (key, value) in fields) entry[key] = value; steps.Add(entry); }
        ServiceBusReceiver Receiver(bool dlq = false) => client.CreateReceiver(queue, new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock, PrefetchCount = 0, SubQueue = dlq ? SubQueue.DeadLetter : SubQueue.None });
        async Task<ServiceBusReceivedMessage?> Receive(ServiceBusReceiver receiver, string step, bool dlq = false)
        {
            try {
                var m = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(3), ct);
                if (m is null) { Add(step, (dlq ? "dlq_received" : "received", false)); return null; }
                if (!tokens.ContainsKey(m.LockToken)) tokens[m.LockToken] = "T" + (tokens.Count + 1);
                var remaining = m.LockedUntil - DateTimeOffset.UtcNow;
                Add(step, (dlq ? "dlq_received" : "received", true), ("message_id", m.MessageId == id ? "M1" : "unexpected"), ("lock_token", tokens[m.LockToken]), ("body_hex", Convert.ToHexString(m.Body.ToArray()).ToLowerInvariant()), ("delivery_count", m.DeliveryCount), ("locked_until_in_range", remaining > TimeSpan.Zero && remaining <= TimeSpan.FromSeconds(lockSeconds + 2)), ("dlq_reason", dlq ? m.DeadLetterReason : null));
                return m;
            } catch (Exception ex) when (ex is not OperationCanceledException) { Add(step, (dlq ? "dlq_received" : "received", false), ("error_reason", Reason(ex))); return null; }
        }
        async Task Settle(string step, Func<Task> action) { try { await action(); Add(step, ("settlement_outcome", "success")); } catch (Exception ex) when (ex is not OperationCanceledException) { Add(step, ("settlement_outcome", "error"), ("error_reason", Reason(ex))); } }
        await using var receiver = Receiver();
        try
        {
            await sender.SendMessageAsync(new ServiceBusMessage(new BinaryData(body)) { MessageId = id }, ct); Add("send", ("message_id", "M1"), ("body_hex", Convert.ToHexString(body).ToLowerInvariant()));
            var m = await Receive(receiver, "receive_1");
            if (m is not null)
            {
                if (caseName == "completion") { await Settle("complete", () => receiver.CompleteMessageAsync(m, ct)); await WaitLock(m, lockSeconds, ct); await Receive(receiver, "after_lock_expiry"); }
                if (caseName == "abandonment") { await Settle("abandon", () => receiver.AbandonMessageAsync(m, cancellationToken: ct)); var m2 = await Receive(receiver, "receive_2"); if (m2 is not null) await Settle("complete", () => receiver.CompleteMessageAsync(m2, ct)); await Receive(receiver, "after_complete"); }
                if (caseName == "lock_expiry") { await WaitLock(m, lockSeconds, ct); await Settle("late_complete", () => receiver.CompleteMessageAsync(m, ct)); var m2 = await Receive(receiver, "receive_2"); if (m2 is not null) await Settle("complete", () => receiver.CompleteMessageAsync(m2, ct)); }
                if (caseName == "dead_letter_explicit") { await Settle("dead_letter", () => receiver.DeadLetterMessageAsync(m, "ValidationFailed", cancellationToken: ct)); await Receive(receiver, "main_empty"); await using var dlq = Receiver(true); var dm = await Receive(dlq, "dlq_receive", true); if (dm is not null) await Settle("dlq_complete", () => dlq.CompleteMessageAsync(dm, ct)); }
                if (caseName == "dead_letter_exhaustion") { for (var n = 1; n <= 3 && m is not null; n++) { await Settle("abandon_" + n, () => receiver.AbandonMessageAsync(m, cancellationToken: ct)); m = await Receive(receiver, "receive_" + (n + 1)); } await using var dlq = Receiver(true); var dm = await Receive(dlq, "dlq_receive", true); if (dm is not null) await Settle("dlq_complete", () => dlq.CompleteMessageAsync(dm, ct)); }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Add("case_error", ("error_reason", Reason(ex))); }
    }
    await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { schema_version = 1, broker = Opt("name", "local"), cases }, json) + Environment.NewLine);
    Console.WriteLine($"Trace written to {output}"); return 0;
}
catch (Exception ex) { Console.Error.WriteLine($"ERROR: {ex.Message}"); return 2; }

static string Reason(Exception ex) => ex is ServiceBusException sb ? sb.Reason.ToString() : ex.GetType().Name;
static async Task WaitLock(ServiceBusReceivedMessage m, int lockSeconds, CancellationToken ct) { var delay = m.LockedUntil - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(1); if (delay > TimeSpan.FromSeconds(lockSeconds + 3)) throw new InvalidOperationException("Reported lock exceeds configured bound."); if (delay > TimeSpan.Zero) await Task.Delay(delay, ct); }
