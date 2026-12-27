# Benchmark: servicebus-lite

```json
{
  "name": "servicebus-lite",
  "captured_utc": "2026-12-27T21:58:19.4097397+00:00",
  "os": "Microsoft Windows 10.0.26300",
  "architecture": "X64",
  "logical_cores": 24,
  "cpu": "Intel64 Family 6 Model 183 Stepping 1, GenuineIntel",
  "dotnet_sdk": "11.0.101",
  "revision": "1ad76bf567b25825790ba744ba364af850272250",
  "build_flags": "existing Release publish; AOT status unverified",
  "host": "127.0.0.1",
  "port": 25672,
  "readiness_mode": "http",
  "startup_runs": [
    {
      "time_to_ready_ms": 599.853,
      "idle_rss_kb": 60064
    },
    {
      "time_to_ready_ms": 557.13,
      "idle_rss_kb": 59036
    },
    {
      "time_to_ready_ms": 549.481,
      "idle_rss_kb": 58964
    },
    {
      "time_to_ready_ms": 549.733,
      "idle_rss_kb": 59316
    },
    {
      "time_to_ready_ms": 555.855,
      "idle_rss_kb": 59264
    }
  ],
  "warmup": 50,
  "messages": 500,
  "payload_bytes": 256,
  "queue": "orders",
  "results": [
    {
      "concurrency": 1,
      "completed": 500,
      "errors": 0,
      "elapsed_seconds": 0.208,
      "throughput_msg_s": 2409.257,
      "p50_ms": 0.387,
      "p95_ms": 0.54,
      "p99_ms": 0.746,
      "loaded_peak_rss_kb": 71324
    },
    {
      "concurrency": 4,
      "completed": 500,
      "errors": 0,
      "elapsed_seconds": 0.062,
      "throughput_msg_s": 8096.55,
      "p50_ms": 0.441,
      "p95_ms": 0.582,
      "p99_ms": 2.625,
      "loaded_peak_rss_kb": 78856
    }
  ]
}
```
