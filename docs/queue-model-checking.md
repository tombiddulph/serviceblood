# Bounded Model Checking for PeekLock Ownership

`queue_model_test.blood` uses Blood's first-party `verify` package (added as a
`test_deps` dependency in `package.blood` and pinned in `package.lock` to
`refs/tags/v0.0.25`, commit `427981f4d5a53da52eaa1f70b75170bd23c2de46`,
`blake3:aba798d9b2015ce8b0b00bd7c4b261c4eb4dce4e5ebe5681493b44d6226e4b0a`,
`test_only: true`) to exhaustively model-check a bounded version of `Queue`'s
PeekLock state machine and replay traces against the real `Queue`.

## Model Bounds and Verdict

| Parameter | Value |
| --- | --- |
| Receivers | 2 (`Alice = 0`, `Bob = 1`) |
| Pre-enqueued messages | 2 (`seq = 1`, `seq = 2`, enqueued at `t = 0`) |
| `max_delivery_count` | 2 (covers non-exhausting attempt 1 and exhausting final attempt 2) |
| `lock_duration_ticks` | 2 (`MODEL_TICK_NS = 100`, `lock_duration_ns = 200`) |
| Clock progression | Explicit unit `Tick` action (`+100 ns`), enabled while any lock is active |
| Lock token bound | Strictly monotonic `1..=4` (`next_token <= 1 + 2 * 2 = 5`) |
| Actions | `Receive(r)`, `Complete(r)`, `CompleteStale(r)`, `Abandon(r)`, `AbandonStale(r)`, `DeadLetter(r)`, `DeadLetterStale(r)`, `Tick` |
| Symmetry folding | None (`folded = 0`, exact exploration) |
| Explored states | **2,211** |
| Explored edges | **18,152** |
| Max BFS depth | **12** |
| Verdict | **`verify.Proof.Proved`** (`space.is_exhausted() == true`) |

Unlike a `.Bounded` or `.Sampled` run, `verify.spec(...).try_explore(...)`
exhausts the entire finite reachable graph of the bounded model and asserts
`Proof.Proved` explicitly.

## Checked Invariants

Checked on every reachable state and transition via `Model.check`:

1. **Exclusive lock ownership** (`exclusive_lock_ownership`): Alice and Bob
   never simultaneously hold an active lock on the same message, and no two
   active locks share the same lock token.
2. **Stale-token rejection and non-mutation** (`stale_token_rejected`,
   `stale_token_no_mutation`): Any `complete`, `abandon`, or `dead_letter`
   attempt using a stale, expired, or superseded token must return an error
   (`.LockExpired` when unreclaimed in the lock table, `.UnknownOrStaleToken`
   otherwise) and must not change any message's logical state, delivery count,
   remaining time, or another receiver's active lock.
3. **Completion permanence** (`completion_permanence`): Once a message is
   completed (recorded monotonically in `completed_mask`), it never reappears in
   `Active`, `Locked`, or `DeadLettered` state and is never redelivered.
4. **Exclusive state membership** (`exclusive_state_membership`): Every
   unsettled message belongs to strictly one of `Active`, `Locked`, or
   `DeadLettered`, with consistent ownership, token, remaining-tick, and
   delivery-count fields; `next_token` remains within `token_bound`.

## Local Fault Injection and Counterexample

To verify that the checker catches broken token validation (acceptance
criterion #2), `model_settle` in `queue_model_test.blood` was **temporarily**
mutated locally to bypass the `lock_token` equality check and settle by the
receiver's remembered sequence number instead. Running
`blood test --show-output -k "bounded model"` immediately failed with:

```text
servicebus_queue_model stale_token_rejected custom:stale, expired, or superseded token settlement unexpectedly succeeded
servicebus_queue_model breaks stale_token_rejected custom:stale, expired, or superseded token settlement unexpectedly succeeded after 4 steps
[Receive(Alice), Abandon(Alice), Receive(Alice), CompleteStale(Alice)]
```

The deliberate breakage and temporary diagnostic prints were completely
reverted afterward so both `queue.blood` and the model in `queue_model_test.blood`
remain clean. Only the deterministic regression test remains in
`queue_model_test.blood`, which replays:

- The exact 4-step BFS counterexample
  `[Receive(Alice), Abandon(Alice), Receive(Alice), CompleteStale(Alice)]`
  against the real `Queue` (asserting `.Err(.UnknownOrStaleToken)` and that
  the newer lock remains intact until completed), and
- The 5-step cross-receiver expiry variant
  `[Receive(Alice), Tick, Tick, Receive(Bob), Complete(Alice)]`.

## Replay Against the Real Queue

`replay_sequence` drives both the pure model and a real `Queue` (under
`std.sys.Clock.Test`) step-by-step. At every step it asserts:

- identical `Receive` outcome (`sequence_number`, `lock_token`,
  `delivery_count`),
- identical settlement outcome (`.Ok(())`, `.Err(.LockExpired)`, or
  `.Err(.UnknownOrStaleToken)`),
- `q.check_invariants() == true`, and
- identical `q.message_state(seq)` for both messages.

Covered replay suites:

- **Counterexample regression**: the 4-step abandoned-token counterexample and
  the 5-step cross-receiver expired-lock variant.
- **Boundary sequences**: exact-expiry settlement (`LockExpired` followed by
  redelivery and `UnknownOrStaleToken`), abandon exhaustion into DLQ, timeout
  exhaustion into DLQ, explicit dead-lettering with stale-token probes, and
  dual-receiver lock interleaving.
- **Property-generated traces**: `verify.property(seed: 515, trials: 150, ...)`
  generates 150 random legal action traces of length `1..20` and verifies full
  model-to-queue agreement on every step.

## Unexplored Cases

This proof is strictly limited to the bounded model above and does **not**
cover:

- More than 2 receivers or more than 2 messages in the queue.
- Dynamic `enqueue` interleaved with deliveries/settlements or DLQ draining
  (`receive_dead_letter`) during model exploration.
- `max_delivery_count` values other than `2` (for example `1`, `3`, or the
  default `10`).
- Destructive `receive()` or `peek()`/`peek_dead_letter()` interleaved with
  PeekLock in the model.
- Non-unit clock jumps, zero-duration locks, or `u64` timestamp overflow.
- Concurrent/multi-threaded access, lock renewal, or asynchronous cancellation.
- Network framing (AMQP 1.0), client interoperability, or crash recovery /
  durable persistence.
