# Simulated Local Authentication (`$cbs` & SASL)

This document describes the simulated authentication layer implemented in [amqp_auth.blood](../amqp_auth.blood) for GitHub issue #10.

> **Warning: Local loopback testing only — NOT for production.**
> This layer simulates authentication for plaintext loopback development with dummy credentials (such as `UseDevelopmentEmulator=true` and `SAS_KEY_VALUE`). It does **not** implement TLS, does **not** perform cryptographic signature validation, and must never be exposed to untrusted networks or used with real Azure credentials.

## Supported Protocol Subset

### 1. SASL 1.0 Layer (OASIS AMQP 1.0 Part 5.3)

All SASL frames use frame type `0x01` and channel `0`:

| Performative | Descriptor | Behavior |
| --- | --- | --- |
| `sasl-mechanisms` | `0x40` | Advertises `[Symbol("MSSBCBS"), Symbol("ANONYMOUS")]` as an AMQP symbol array immediately after echoing `AMQP\x03\x01\x00\x00`. Single-symbol encoding is also accepted when decoding. |
| `sasl-init` | `0x41` | Accepts exact mechanism names `MSSBCBS` and `ANONYMOUS`. Rejects all other mechanisms (e.g., `PLAIN`, `EXTERNAL`, empty string, or lowercase variants). The `initial-response` field is ignored and never stored in diagnostics. |
| `sasl-outcome` | `0x44` | Returns `code = 0` (`ok`) on supported mechanisms and transitions to await `AMQP\x00\x01\x00\x00`. Returns `code = 1` (`auth`) on unsupported mechanisms and closes the connection cleanly. |

Any SASL frame arriving with a frame type other than `0x01` or a channel other than `0` is rejected with a static error code (`invalid-frame-type` / `invalid-channel`).

### 2. Claims-Based Security (`$cbs`) `put-token`

After AMQP `Open` and session `Begin`, clients attach a request sender link targeting `$cbs` and a response receiver link sourcing from `$cbs`.

- **Request (`put-token`)**:
  - `Properties`: `message-id` (any `AmqpValue`, preserved verbatim for correlation) and optional `reply-to`.
  - `ApplicationProperties`:
    - `operation`: must equal `"put-token"`.
    - `type`: non-empty token type string (e.g. `"servicebus.windows.net:sastoken"`).
    - `name`: entity audience (e.g. `"amqp://127.0.0.1:5672/orders"`, `"sb://localhost/orders"`, or `"orders"`), normalized strictly to remove any scheme/authority without allowing query strings or path traversal.
  - Message body (`Data` or `AmqpValue`): **discarded immediately upon parsing**. Signatures, expiry timestamps, and shared access keys are **not** verified.
- **Response**:
  - `Properties`: `correlation-id` set to the request's `message-id`, and `to` set to the request's `reply-to` when present.
  - `ApplicationProperties`:
    - Valid `put-token`: `status-code = 202` (`int`), `status-description = "Accepted"`.
    - Invalid operation or missing/malformed required fields: `status-code = 400` (`int`), `status-description = "Bad Request"`.
  - Message body: omitted.
  - If the client's `$cbs` transfer was not pre-settled, the server acknowledges settlement with an `accepted` `Disposition` (`settled = true`).
  - The response is queued until the `$cbs` receiver grants link credit. Each response consumes one credit.

### 3. Queue Addressing & Unknown Entities

Link source and target addresses are normalized strictly:

- `"$cbs"` (including `"/$cbs"` or `"amqp://host:port/$cbs"`) resolves to the CBS endpoint.
- Configured queue names (e.g. `"orders"`, `"/$queue"` single leading slash, or `amqp://`, `amqps://`, `sb://` URIs with a non-empty authority) resolve to `.Queue(name)`.
- Anything else—including empty strings, `"unknown-queue"`, `"orders/$management"`, `"../orders"`, `"//orders"`, trailing slashes, query strings (`?`), fragments (`#`), backslashes (`\`), unknown URI schemes (`http://`), or case mismatches (`"$CBS"`)—resolves to `.Unknown`.

When a client attempts to `Attach` to an `.Unknown` entity, the server responds per OASIS AMQP 1.0 Part 2.6.3 without disturbing healthy links or the connection:

1. Echoes `Attach` with the opposite role and the rejected terminus (`target` for client senders, `source` for client receivers) cleared to `Null`.
2. Immediately sends `Detach(closed = true, error = { condition: "amqp:not-found", description: "Entity not found" })`.

## Redaction Guarantees

All diagnostics flow through `DiagnosticEvent` and `format_diagnostic`, and all error types (`AuthError`) carry only fixed variant tags:

- **Never stored or logged**: CBS message bodies (SAS tokens), SAS keys, `sasl-init.initial-response`, and `sasl-outcome.additional-data`.
- **Sanitized metadata only**:
  - SASL mechanism names are emitted only if they match RFC 4422 Section 3.1 (`[A-Z0-9_-]{1,20}`); otherwise they are formatted as `<invalid-mechanism>`.
  - CBS `operation` values are restricted to `put-token`, `<missing>`, or `<unsupported>`.
  - Entity names, token types, and link names containing `=`, `&`, `?`, `;`, `%`, whitespace, control bytes, `SharedAccessSignature`, or exceeding 64 bytes are replaced with `<redacted>`.
  - Stored `CbsAuthorization` records contain only `{ mechanism, entity, status_code }`.
- Structs that temporarily hold sensitive bytes during decoding (`SaslInit`, `SaslOutcome`, `SaslPerformative`) intentionally do not derive `Show`.

The secret redaction unit test and live loopback TCP test in [amqp_auth.blood](../amqp_auth.blood) inject sentinel secrets into `initial-response`, CBS message bodies, and malformed header/property fields, and assert none of the sentinel strings appear in any emitted diagnostic line.
