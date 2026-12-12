# Spinneret.EventSourcing.Firestore

The [`Spinneret.EventSourcing`](event-sourcing.md) store in Firestore: a head document per stream, its events in a
subcollection beneath it, and the read models and anything else a write must commit with in the same transaction.

Read [event-sourcing.md](event-sourcing.md) first for aggregates, decisions and codecs; this page is the Firestore
half.

## Install

```sh
dotnet add package Spinneret.EventSourcing.Firestore
```

```csharp
services.AddSingleton(_ => new FirestoreDbBuilder { ProjectId = "…" }.Build());
services.AddFirestoreEventStore<TaskAggregate, TaskKey, TaskState, TaskEvent>(store => store
    .UseLayout<TaskStreamLayout>()          // where each stream lives
    .UseCodec<TaskEventCodec>()             // how its events are stored
    .UseSnapshots<TaskStateCodec>()         // optional: the state kept on each stream's head
    .AlarmAt(2000, 5_000_000)               // optional: log an error past these events or bytes
    .AddProjection<TaskReadModel>()         // zero or more read models
    .AddParticipant<TaskOutbox>());         // zero or more other writes in the commit
```

This registers `IEventStore<TaskKey, TaskState, TaskEvent>` and `IEventStreamReader<TaskKey, TaskEvent>` as
singletons. Every part is keyed by the aggregate type, so two aggregates never share a layout or codec even when their
keys share a type. Leaving out the layout or the codec fails at registration.

## Requires

| | |
|---|---|
| **A host-registered `FirestoreDb`** | Resolved when the store is first resolved. |
| **An `IFirestoreStreamLayout<TKey>`** | Names each stream's head document. |
| **An `IEventCodec<TEvent>`** | Usually a `JsonEventCodec<TEvent>`. |

## The parts

- **`IFirestoreStreamLayout<TKey>`** returns the head document of a stream. The events are a subcollection beneath it,
  so whatever deletes the head's collection recursively takes them with it — useful for wiping a tenant.
- **`FirestoreProjection<TKey, TEvent, TModel, TDocument>`** is a read model document written in the commit. It
  folds the stream's events one at a time (`Evolve`) and never sees the aggregate's state. A write reads the stored
  document, applies only the events it appends and stores it again, so `ToDocument` and `FromDocument` must lose
  nothing `Evolve` reads: pin that with `Projections.Problems`. A null model deletes the document. Bump its `Version`
  whenever it would write something different for the same history: the store folds the whole history for it on the
  stream's next write, and whatever schedules rebuilds for the streams nobody writes to keys them on `Name` and
  `Version`, finding an aggregate's projections with `serviceProvider.ProjectionsOf<TAggregate, TKey, TEvent>()`.
- **`IFirestoreStreamParticipant<TKey, TState, TEvent>`** writes something else in the transaction, such as an outbox
  row, from the `StreamChange` — the state before and after, and each event with the state it met. It runs after the
  store's reads, so it may only write. It may return a callback that runs once the commit succeeds; only the attempt
  that commits has its callback run, and a failing callback is logged, never thrown, since the change is already
  committed.

The store owns the transaction: code using it depends on the storage-neutral `IEventStore` alone, and anything that
must commit with a write joins as a participant.

## Infrastructure

**None.** Reads are by document and by the `version` field of a single subcollection, which Firestore serves from
automatic single-field indexes.

## Document shape

| Document | Fields |
|---|---|
| Stream head (the layout's document) | `version` — the last event's version; `purging` — set once a purge begins; `storedBytes`; `snapshot` — `streamVersion`, `codecVersion` and `data`, with snapshots; `projections` — the version of each projection that wrote its read model |
| `events/{version}`, the id zero-padded to ten digits | `version`, `type` and `data` from the codec, `recordedAt` server timestamp |

Every write reads and writes the head, which is what makes two concurrent appends conflict, and reads its read models
in the transaction. It reads the events only when the head holds no current snapshot, a read model was written by an
older version of its projection, or the decision folds a view; committed events are immutable, so they are read
outside the transaction, which keeps a write from locking the whole stream. The head is written whole, so a writer
that knows nothing of snapshots drops the snapshot, and the next write folds the events again.

## Gotchas

- **A state larger than 512 KiB is not snapshotted**, since the head is one document of at most 1 MiB: its writes fold
  the events, and the store logs a warning.
- **A transaction holds at most 500 writes.** A decision takes one per event, one for the head and one per
  projection, and is refused before anything is written when that exceeds 500. The participants' writes are theirs
  to count.
- **A purge runs in steps**, so a stream of any length can go: it marks the head `purging`, which stops every write
  and rebuild with `StreamBeingPurgedException`; deletes the events in batches; then deletes the head and the read
  models together. Run it again to finish one that was interrupted.
- **A gap in a stream's events fails the read.** The head and its events are written in one transaction, so a gap
  means the stream was edited by hand.
- **Firestore only, deliberately.** An aggregate's events, read models and participants' rows commit in one
  transaction, so a store in another database is only useful once the read models and the outbox live there too.
