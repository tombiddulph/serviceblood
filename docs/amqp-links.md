# AMQP 1.0 Links and Queue Settlement (`amqp_links.blood`)

This module implements AMQP 1.0 link performatives (`Attach`, `Flow`, `Transfer`, `Disposition`, `Detach`), terminus types (`Source`, `Target`), delivery outcomes (`Accepted`, `Rejected`, `Released`, `Modified`), and a queue-backed link engine (`LinkSession` + `serve_queue_listener`) connected to `servicebus_blood.Queue`.

## Performative and Message Mapping

### Delivery tag and lock token
Each outgoing PeekLock delivery assigns a deterministic 16-byte `delivery-tag` matching the UUID/GUID width expected by Azure Service Bus clients:

- Bytes `0..4`: ASCII `"SBLK"` (`0x53 0x42 0x4c 0x4b`)
- Bytes `4..8`: `0x00 0x00 0x00 0x00`
- Bytes `8..16`: big-endian monotonic `lock_token` (`u64`)

`LinkSession` maps `(channel, delivery_id) -> UnsettledDelivery { lock_token, ... }` until the delivery is settled, detached, or closed.

### Outgoing message encoding (`encode_servicebus_message`)
- `Header` (`0x70`): `delivery-count = delivery.delivery_count - 1` (OASIS prior failed attempts, `0` on initial delivery).
- `MessageAnnotations` (`0x72`):
  - `x-opt-locked-until`: AMQP `Timestamp` (Unix epoch milliseconds computed from `Clock.wall()` plus remaining monotonic lock duration).
  - `x-opt-sequence-number`: AMQP `Long` (`message.sequence_number`).
  - `x-opt-enqueued-time`: AMQP `Timestamp` (Unix epoch milliseconds estimated from the enqueue time and current clocks).
- `Properties` (`0x73`): emitted when `message_id` is `Some`, placing `message-id` at index `0`.
- `Data` (`0x75`): exact binary payload bytes.

### Incoming message decoding (`decode_incoming_message`)
Accepts ordered standard AMQP message sections (`0x70`..`0x78`), extracts `Data` binary bytes (concatenating multiple `Data` sections when present) or a binary `AmqpValue`, and extracts optional `Properties.message-id` (string). Messages without a binary body section are rejected with `LinkError.InvalidMessage`.

## Link Credit Rules
- Incoming sender links (`role = false` from peer) are granted `sender_link_credit` (default `100`) upon `Attach`, replenished whenever remaining credit drops to or below `sender_credit_low_water` (default `25`).
- Outgoing receiver links (`role = true` from peer) start strictly with `link_credit = 0`. No `Transfer` is emitted until the peer grants credit via `Flow`.
- On `Flow`, credit is updated using the AMQP 1.0 Part 2.6.7 formula `delivery_count_peer + link_credit_peer - delivery_count_broker`, clamped to `>= 0`.
- Each outgoing `Transfer` decrements `link_credit` by `1` and increments `delivery_count` by `1`.
- `Flow` with `drain = true` delivers available messages up to credit, zeroes remaining credit, advances `delivery_count` accordingly, and echoes `Flow`.

## Disposition and Stale Lock Handling
- `Accepted` (`0x24`) -> `Queue.complete(lock_token)`.
- `Released` (`0x26`) or `Modified` (`0x27`) -> `Queue.abandon(lock_token)` (re-pumping receivers with available credit).
- `Rejected` (`0x25`) -> `Queue.dead_letter(lock_token, reason)`.
- Ranged dispositions are bounded by `MAX_DISPOSITION_RANGE` (`1024`).
- If `Queue` returns `LockExpired` or `UnknownOrStaleToken`, the stale mapping is removed without mutating any newer delivery. If the peer sent `settled = false`, the broker replies with a settled `Disposition` carrying `Rejected("com.microsoft:message-lock-lost")`.

## Fragmented Transfer Limits and Single-Frame Policy
Multi-frame / fragmented transfers are **explicitly not supported** in this milestone to avoid unbounded partial-transfer reassembly buffers:

1. **Incoming `more = true`**: rejected immediately by removing the sender link and sending `Detach(closed = true, error = "amqp:not-implemented")`. Nothing is enqueued.
2. **Incoming `aborted = true`**: rejected immediately with `Detach(closed = true, error = "amqp:decode-error")`.
3. **Oversized incoming payload (`> max_message_size`, default `65536` bytes)**: rejected immediately with `Detach(closed = true, error = "amqp:link:message-size-exceeded")`.
4. **Oversized outgoing transfer (`payload.len() > max_message_size` or encoded frame `> negotiated max_frame_size`)**: the broker abandons the lock (returning the message to active state without dropping it) and detaches the receiver link with `amqp:link:message-size-exceeded`.

## Detach and Disconnect Cleanup
- On `Detach`: removes the link and abandons all unsettled deliveries belonging to `(channel, handle)`.
- On `End`: removes all links on that channel and abandons all unsettled deliveries belonging to that channel.
- On `Close`, protocol error, cancellation, or abrupt TCP disconnect (EOF/socket error): `defer` in `serve_queue_connection` calls `release_all_unsettled`, abandoning every active lock held by that connection so another receiver can immediately receive the message without waiting for lock expiry.
- Already-expired or superseded lock tokens encountered during teardown are ignored cleanly.
