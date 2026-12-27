using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using Azure.Messaging.ServiceBus;

try { return await Bench.Run(args); }
catch (Exception e) { Console.Error.WriteLine(e); return 2; }

static class Bench
{
    public static async Task<int> Run(string[] args)
    {
        var opts = new Dictionary<string, List<string>>();
        for (int i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--") || i + 1 == args.Length) throw new ArgumentException("Options require --key value pairs");
            var key = args[i][2..];
            if (!opts.TryGetValue(key, out var values)) opts[key] = values = new();
            values.Add(args[i + 1]);
        }
        string Get(string key, string fallback = "") => opts.TryGetValue(key, out var v) ? v[^1] : fallback;
        int Number(string key, int fallback, int min, int max) => int.TryParse(Get(key, fallback.ToString()), out var n) && n >= min && n <= max ? n : throw new ArgumentException($"Invalid --{key}");
        var allowed = new[] { "name", "command", "args", "env", "host", "port", "readiness-mode", "admin-port", "startup-runs", "warmup", "messages", "payload-bytes", "concurrency", "queue", "output", "revision", "build-flags", "timeout-seconds" };
        foreach (var k in opts.Keys) if (!allowed.Contains(k)) throw new ArgumentException($"Unknown option --{k}");
        string host = Get("host", "127.0.0.1"), command = Get("command"), mode = Get("readiness-mode", "tcp");
        if (host != "127.0.0.1" && host != "localhost") throw new ArgumentException("Only loopback is permitted");
        if (!new[] { "stdout", "http", "tcp" }.Contains(mode) || (mode == "stdout" && command == "")) throw new ArgumentException("Invalid readiness mode");
        int port = Number("port", 5672, 1, 65535), admin = Number("admin-port", 5300, 1, 65535);
        int runs = Number("startup-runs", 5, 1, 100), warmup = Number("warmup", 50, 0, 100000), messages = Number("messages", 500, 1, 1000000), size = Number("payload-bytes", 256, 0, 1000000), timeout = Number("timeout-seconds", 30, 1, 600);
        var concurrencies = Get("concurrency", "1,4").Split(',').Select(int.Parse).ToArray();
        if (concurrencies.Any(x => x < 1 || x > 256)) throw new ArgumentException("Invalid concurrency");
        var env = new Dictionary<string, string>();
        foreach (var item in opts.GetValueOrDefault("env") ?? new()) { int p = item.IndexOf('='); if (p <= 0) throw new ArgumentException("--env requires KEY=VALUE"); env[item[..p]] = item[(p + 1)..]; }
        var startup = new List<object>();
        if (command != "") for (int i = 0; i < runs; i++)
        {
            using var broker = await Broker.Start(command, Get("args"), env, host, port, admin, mode, timeout);
            startup.Add(new { time_to_ready_ms = Math.Round(broker.ReadyMs, 3), idle_rss_kb = broker.Rss() });
        }
        using var active = command == "" ? null : await Broker.Start(command, Get("args"), env, host, port, admin, mode, timeout);
        if (active == null) await Broker.WaitReady(null, host, port, admin, mode, timeout, null);
        var results = new List<object>();
        var connection = $"Endpoint=sb://{host}:{port};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";
        await using var client = new ServiceBusClient(connection, new ServiceBusClientOptions { TransportType = ServiceBusTransportType.AmqpTcp, RetryOptions = new ServiceBusRetryOptions { MaxRetries = 0, TryTimeout = TimeSpan.FromSeconds(timeout) } });
        foreach (int concurrency in concurrencies)
        {
            await using var sender = client.CreateSender(Get("queue", "orders"));
            await using var receiver = client.CreateReceiver(Get("queue", "orders"), new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.PeekLock });
            var starts = new ConcurrentDictionary<string, long>();
            var latencies = new ConcurrentBag<double>(); int errors = 0; long peak = active?.Rss() ?? 0;
            using var stop = new CancellationTokenSource();
            var sampler = Task.Run(async () => { while (!stop.IsCancellationRequested) { peak = Math.Max(peak, active?.Rss() ?? 0); try { await Task.Delay(10, stop.Token); } catch (OperationCanceledException) { break; } } });
            async Task Batch(int count, bool measure)
            {
                int next = -1;
                await Task.WhenAll(Enumerable.Range(0, concurrency).Select(async _ => {
                    while (Interlocked.Increment(ref next) < count)
                    {
                        try {
                            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
                            var message = new ServiceBusMessage(new byte[size]) { MessageId = Guid.NewGuid().ToString("N") };
                            starts[message.MessageId] = Stopwatch.GetTimestamp();
                            await sender.SendMessageAsync(message, cts.Token);
                            var received = await receiver.ReceiveMessageAsync(TimeSpan.FromSeconds(timeout), cts.Token) ?? throw new TimeoutException("Receive timed out");
                            await receiver.CompleteMessageAsync(received, cts.Token);
                            if (!starts.TryRemove(received.MessageId, out var started)) throw new InvalidOperationException("Unexpected message; queue must be empty and dedicated to benchmark");
                            if (measure) latencies.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                        } catch (Exception ex) { Interlocked.Increment(ref errors); Console.Error.WriteLine($"Operation failed: {ex.Message}"); }
                    }
                }));
            }
            await Batch(warmup, false); starts.Clear();
            var watch = Stopwatch.StartNew(); await Batch(messages, true); watch.Stop();
            stop.Cancel(); await sampler;
            var sorted = latencies.Order().ToArray();
            double? Percentile(double p) => sorted.Length == 0 ? null : Math.Round(sorted[(int)Math.Ceiling(p * sorted.Length) - 1], 3);
            results.Add(new { concurrency, completed = sorted.Length, errors, elapsed_seconds = Math.Round(watch.Elapsed.TotalSeconds, 3), throughput_msg_s = Math.Round(sorted.Length / watch.Elapsed.TotalSeconds, 3), p50_ms = Percentile(.50), p95_ms = Percentile(.95), p99_ms = Percentile(.99), loaded_peak_rss_kb = active == null ? (long?)null : peak });
        }
        var report = new { name = Get("name", "broker"), captured_utc = DateTimeOffset.UtcNow, os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.OSArchitecture.ToString(), logical_cores = Environment.ProcessorCount, cpu = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER") ?? ReadCpu(), dotnet_sdk = SdkVersion(), revision = Get("revision", "unspecified"), build_flags = Get("build-flags", "unspecified"), host, port, readiness_mode = mode, startup_runs = startup, warmup, messages, payload_bytes = size, queue = Get("queue", "orders"), results };
        string json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
        string path = Get("output", "bench-result"); File.WriteAllText(path + ".json", json + Environment.NewLine);
        var md = new System.Text.StringBuilder().AppendLine($"# Benchmark: {report.name}").AppendLine().AppendLine("```json").AppendLine(json).AppendLine("```");
        File.WriteAllText(path + ".md", md.ToString()); Console.WriteLine(json);
        return results.Any(x => (int)x.GetType().GetProperty("errors")!.GetValue(x)! != 0) ? 1 : 0;
    }
    static string ReadCpu() { try { return File.ReadLines("/proc/cpuinfo").First(x => x.StartsWith("model name")).Split(':', 2)[1].Trim(); } catch { return "unknown"; } }
    static string SdkVersion() { try { using var p = Process.Start(new ProcessStartInfo("dotnet", "--version") { RedirectStandardOutput = true, UseShellExecute = false })!; var s = p.StandardOutput.ReadToEnd().Trim(); p.WaitForExit(5000); return s; } catch { return "unknown"; } }
}

sealed class Broker : IDisposable
{
    readonly Process process; public double ReadyMs { get; private set; }
    Broker(Process p) => process = p;
    public long Rss() { try { process.Refresh(); return process.WorkingSet64 / 1024; } catch { return 0; } }
    public void Dispose() { try { if (!process.HasExited) { process.Kill(true); process.WaitForExit(5000); } } finally { process.Dispose(); } }
    public static async Task<Broker> Start(string command, string arguments, Dictionary<string,string> env, string host, int port, int admin, string mode, int timeout)
    {
        var info = new ProcessStartInfo(command, arguments) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var (k,v) in env) info.Environment[k] = v;
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var p = new Process { StartInfo = info, EnableRaisingEvents = true };
        p.OutputDataReceived += (_, e) => { if (e.Data == $"READY 127.0.0.1:{port}") ready.TrySetResult(); };
        p.ErrorDataReceived += (_, _) => { };
        var watch = Stopwatch.StartNew();
        if (!p.Start()) throw new InvalidOperationException("Could not start broker");
        var broker = new Broker(p);
        try { p.BeginOutputReadLine(); p.BeginErrorReadLine(); await WaitReady(p, host, port, admin, mode, timeout, ready.Task); broker.ReadyMs = watch.Elapsed.TotalMilliseconds; return broker; }
        catch { broker.Dispose(); throw; }
    }
    public static async Task WaitReady(Process? p, string host, int port, int admin, string mode, int timeout, Task? stdout)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeout));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(1) };
        while (!cts.IsCancellationRequested)
        {
            if (p?.HasExited == true) throw new InvalidOperationException($"Broker exited with code {p.ExitCode}");
            try {
                if (mode == "stdout" && stdout!.IsCompletedSuccessfully) return;
                if (mode == "tcp") { using var tcp = new TcpClient(); await tcp.ConnectAsync(IPAddress.Loopback, port, cts.Token); return; }
                if (mode == "http") { using var response = await http.GetAsync($"http://127.0.0.1:{admin}/health", cts.Token); if (response.IsSuccessStatusCode) return; }
            } catch (Exception ex) when (ex is HttpRequestException or SocketException or TaskCanceledException) { }
            await Task.Delay(20, cts.Token);
        }
        throw new TimeoutException("Readiness timed out");
    }
}
