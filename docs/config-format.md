# Emulator `Config.json` Format

`serviceblood.config` (`config.blood`) loads and validates configuration files compatible with the official [Azure Service Bus Emulator](https://github.com/Azure/azure-service-bus-emulator-installer) `Config-schema.json`.

## Parsing and safety limits

- Input is read through `std.sys.Fs` in `load_config_file(path)` or passed directly to `parse_config(input)`.
- `load_config_file` checks file size with `std.sys.Fs.stat` before reading file contents.
- Single-line `//` comments outside JSON strings are stripped before parsing (strings such as URLs containing `//` are preserved).
- A bounded recursive-descent JSON parser rejects malformed JSON, invalid UTF-8, duplicate object keys, trailing content, leading zeros in numbers, and unescaped control characters.
- Default limits:

| Limit | Constant | Value |
| --- | --- | --- |
| Maximum input size | `MAX_CONFIG_BYTES` | `1_048_576` bytes (1 MiB) |
| Maximum JSON nesting depth | `MAX_JSON_DEPTH` | `32` |
| Maximum JSON elements | `MAX_JSON_ELEMENTS` | `65_536` |
| Maximum queues + topics per namespace | `MAX_ENTITIES_PER_NAMESPACE` | `50` |
| Maximum subscription rules per namespace | `MAX_RULES_PER_NAMESPACE` | `1_000` |

## Top-level structure

```json
{
  // Optional single-line comments are tolerated outside strings
  "UserConfig": {
    "Namespaces": [
      {
        "Name": "sbemulatorns",
        "Queues": [],
        "Topics": []
      }
    ],
    "Logging": {
      "Type": "File"
    }
  }
}
```

| Field | Required | Default | Notes |
| --- | --- | --- | --- |
| `UserConfig` | Yes | — | Top-level configuration object. |
| `UserConfig.Namespaces` | Yes | — | Array of namespace objects. Names must be unique (case-insensitive). |
| `UserConfig.Logging` | No | `{ "Type": "File" }` | Optional object; `null` uses the default. |
| `UserConfig.Logging.Type` | No | `"File"` | Stored in `BrokerConfig.logging_type`. |

## Namespace fields

| Field | Required | Default | Notes |
| --- | --- | --- | --- |
| `Name` | Yes | — | Valid entity name. |
| `Queues` | No | `[]` | Array of queue objects. |
| `Topics` | No | `[]` | Array of topic objects. |

Queue and topic names share a namespace entity space and must be unique (ASCII case-insensitive). Combined `Queues.len() + Topics.len()` must not exceed `50`.

## Queue fields

| Field (`Properties.*`) | Required | Default | Parsed type |
| --- | --- | --- | --- |
| `Name` (top-level) | Yes | — | `str` |
| `LockDuration` | No | `"PT1M"` (`60_000_000_000` ns) | `u64` ns (`> 0`) |
| `MaxDeliveryCount` | No | `3` | `u64` (`>= 1`) |
| `DefaultMessageTimeToLive` | No | `"PT1H"` (`3_600_000_000_000` ns) | `u64` ns (`> 0`) |
| `DeadLetteringOnMessageExpiration` | No | `false` | `bool` |
| `RequiresDuplicateDetection` | No | `false` | `bool` |
| `DuplicateDetectionHistoryTimeWindow` | No | `"PT20S"` (`20_000_000_000` ns) | `u64` ns (`> 0`) |
| `RequiresSession` | No | `false` | `bool` |
| `ForwardTo` | No | `None` | `Option<str>` (`""` or `null` -> `None`) |
| `ForwardDeadLetteredMessagesTo` | No | `None` | `Option<str>` (`""` or `null` -> `None`) |

Short lock durations such as `"PT5S"` are accepted for local development and tests.

### Example `orders` queue

Place the queue in the namespace's `Queues` array. Put `Name` on the queue
object and put `LockDuration` and `MaxDeliveryCount` inside its `Properties`
object. This configuration gives `orders` a five-second lock and a maximum
delivery count of three.

```json
{
  "UserConfig": {
    "Namespaces": [
      {
        "Name": "sbemulatorns",
        "Queues": [
          {
            "Name": "orders",
            "Properties": {
              "LockDuration": "PT5S",
              "MaxDeliveryCount": 3
            }
          }
        ],
        "Topics": []
      }
    ],
    "Logging": {
      "Type": "File"
    }
  }
}
```

## Topic fields

| Field (`Properties.*`) | Required | Default | Parsed type |
| --- | --- | --- | --- |
| `Name` (top-level) | Yes | — | `str` |
| `DefaultMessageTimeToLive` | No | `"PT1H"` | `u64` ns (`> 0`) |
| `RequiresDuplicateDetection` | No | `false` | `bool` |
| `DuplicateDetectionHistoryTimeWindow` | No | `"PT20S"` | `u64` ns (`> 0`) |
| `Subscriptions` (top-level) | No | `[]` | `Vec<SubscriptionConfig>` |

## Subscription fields

Subscription names must be unique (ASCII case-insensitive) within their parent topic.

| Field (`Properties.*`) | Required | Default | Parsed type |
| --- | --- | --- | --- |
| `Name` (top-level) | Yes | — | `str` |
| `LockDuration` | No | `"PT1M"` | `u64` ns (`> 0`) |
| `MaxDeliveryCount` | No | `3` | `u64` (`>= 1`) |
| `DefaultMessageTimeToLive` | No | `"PT1H"` | `u64` ns (`> 0`) |
| `DeadLetteringOnMessageExpiration` | No | `false` | `bool` |
| `RequiresSession` | No | `false` | `bool` |
| `ForwardTo` | No | `None` | `Option<str>` (`""` or `null` -> `None`) |
| `ForwardDeadLetteredMessagesTo` | No | `None` | `Option<str>` (`""` or `null` -> `None`) |
| `Rules` (top-level) | No | `[]` | `Vec<RuleConfig>` |

## Rule fields

Rule names must be unique (ASCII case-insensitive) within their parent subscription. The standard name `"$Default"` is permitted; other rule names follow entity name rules.

| Field (`Properties.*`) | Required | Notes |
| --- | --- | --- |
| `Name` (top-level) | Yes | Rule identifier (e.g. `"$Default"` or `"corr-rule"`). |
| `FilterType` | Yes | One of `"True"`, `"False"`, `"Correlation"`, or `"Sql"`. Unknown values fail with `ConfigError.UnknownFilterType`. |
| `CorrelationFilter` | When `FilterType == "Correlation"` | Optional string/null fields: `ContentType`, `CorrelationId`, `Label`, `MessageId`, `ReplyTo`, `ReplyToSessionId`, `SessionId`, `To`. Optional `Properties` object accepts string, integer, or boolean values (stored as `Vec<(str, str)>`). |
| `SqlFilter` | When `FilterType == "Sql"` | Object containing non-empty `SqlExpression` string. |
| `Action` | No | Optional object (or `null`) containing non-empty `SqlExpression` string. |

## ISO-8601 duration format

`parse_iso8601_duration_ns(s: str) -> Result<u64, ConfigError>` accepts durations matching:

```text
P[nD][T[nH][nM][n[.f]S]]
```

- Examples: `PT5S`, `PT20S`, `PT1M`, `PT5M`, `PT1H`, `P1D`, `P1DT2H3M4S`, `PT1.5S`.
- Up to 9 fractional second digits (nanosecond precision) are supported.
- Empty strings, `"P"`, `"PT"`, trailing `"T"`, signed values (`-`/`+`), calendar units (`Y`, `M` before `T`, `W`), out-of-order or duplicate units, and `u64` overflow are rejected with `ConfigError.InvalidDuration`.
- Entity duration properties (`LockDuration`, `DefaultMessageTimeToLive`, `DuplicateDetectionHistoryTimeWindow`) additionally require values greater than zero.

## Entity name validation

Queue, topic, subscription, namespace, and non-empty forwarding target names must:

- Be non-empty.
- Contain only ASCII characters matching `[A-Za-z0-9._/-]`.
- Not start or end with `/`.
- Not contain `..` or `//`.

## Single-queue fallback

When no `Config.json` is provided, use:

```blood
BrokerConfig.default_single_queue(name, lock_duration_ns, max_delivery_count)
```

This constructs a `BrokerConfig` with namespace `"sbemulatorns"`, logging type `"File"`, one queue with the supplied settings, and emulator defaults for the remaining properties.
