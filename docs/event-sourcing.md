# Spinneret.EventSourcing

Event-sourced aggregates written as deciders: an aggregate is a fold (`Initial` and `Evolve`) plus pure decide
functions, and an event store appends what a decision answers. The package holds the model and the storage-neutral
port; a store adapter such as [`Spinneret.EventSourcing.Firestore`](event-sourcing-firestore.md) implements it.

Use it for shared data whose every change others must see and be able to undo. It is not a general persistence
layer: every write folds the whole stream, which suits streams of hundreds of events, not millions.

## Install

```sh
dotnet add package Spinneret.EventSourcing
dotnet add package Spinneret.EventSourcing.Firestore    # a store
dotnet add package Spinneret.EventSourcing.Testing      # in test projects
```

## The model

An aggregate is a static fold over a state union and an event union:

```csharp
public sealed record Open(string Title);
public sealed record Done(string Title);
public union TaskState(Open, Done);

public sealed record Opened(string Title);
public sealed record Completed;
public sealed record Reopened;
public union TaskEvent(Opened, Completed, Reopened);

public sealed class TaskAggregate : IAggregate<TaskState, TaskEvent>
{
    public static TaskState Initial => new Open(Title: "");

    public static TaskState Evolve(TaskState state, TaskEvent @event) => @event switch
    {
        Opened opened => new Open(opened.Title),
        Completed => state switch { Open open => new Done(open.Title), _ => state },
        Reopened => state switch { Done done => new Open(done.Title), _ => state }
    };
}
```

`Evolve` is the only way state changes — on write, on load and on rebuild — so it is total and deterministic. It
reads ids and times from the event, never from a clock or `Guid.NewGuid()`, or a rebuild would produce a different
state than the writes did. An event that cannot apply leaves the state unchanged rather than throwing: a throw would
make the stream impossible to load ever again.

A decide function answers a `Decision<TEvent, TError>`: an error to refuse, `[]` to change nothing, or the events to
append. Both convert implicitly:

```csharp
public static Decision<TaskEvent, TaskError> Complete(Versioned<TaskState> task, long expectedVersion) =>
    task.State switch
    {
        _ when task.Version != expectedVersion => TaskError.ChangedMeanwhile,
        Done => [],
        Open => [new Completed()]
    };
```

## The store

```csharp
var result = await store.ExecuteAsync<TaskError>(key, task => TaskDecisions.Complete(task, request.Version), ct);
```

`ExecuteAsync` folds the stream, asks the decision, and appends what it decided together with the read models, all in
one transaction. A refusal or an empty decision writes nothing. The decision may run more than once when a concurrent
write wins, so it must be pure: resolve everything asynchronous — who acts, their access, the time — before calling.
Name `TError` at the call site; it cannot be inferred from a lambda that returns both an error and events.

`RebuildAsync` writes a stream's read models again from its events, notifying nothing. `PurgeAsync` erases a stream
and its read models for good; it is idempotent and finishes an interrupted purge.

### Reading is a separate fold (CQRS)

A query or a projection depends on `IEventStreamReader<TKey, TEvent>`, never on the aggregate: it folds the events
into its own model and never sees the aggregate's state or its decisions. The decision model and every read model
then change shape independently — the write state holds only what a rule reads, and names, timelines and display
fields belong to a read model.

## Codecs

A stored event is read for as long as its stream exists, so an encoded type name is never renamed or reused. Derive
from `JsonEventCodec<TEvent>`: encode with an exhaustive switch over the event union, so a new event fails to compile
until it has a type name, and decode with a switch over the type name ending in `Unknown`:

```csharp
public sealed class TaskEventCodec : JsonEventCodec<TaskEvent>
{
    public override EncodedEvent Encode(TaskEvent @event) => @event switch
    {
        Opened opened => Encoded("opened", new OpenedData(opened.Title)),
        Completed => Encoded("completed", new CompletedData()),
        Reopened => Encoded("reopened", new ReopenedData())
    };

    public override TaskEvent Decode(EncodedEvent encoded) => encoded.Type switch
    {
        "opened" => new Opened(Read<OpenedData>(encoded).Title),
        "completed" => new Completed(),
        "reopened" => new Reopened(),
        _ => throw Unknown(encoded)
    };

    private sealed record OpenedData(string Title);
    private sealed record CompletedData;
    private sealed record ReopenedData;
}
```

The data records hold primitives only, and the serializer options are pinned inside the codec rather than shared with
an API, so nothing outside it can change how a stored event reads. A breaking change to an event's data gets a new
type name; the old name keeps a decoder that upcasts to the event as it is now.

## Stream budgets

A client writing in a loop could grow a stream without end, and every write folds all of it. A `StreamBudget` bounds
events and stored bytes in two tiers, so a spent budget strands nothing: a change that adds needs `HasRoom`, one that
winds down, removes or undoes needs only `HasReserve` — a quarter beyond — and one that only brings back what a
removal took away checks neither, since it alternates with that removal. The store reports each stream's
`Versioned.StoredBytes` as it encodes it.

## Testing — `Spinneret.EventSourcing.Testing`

Framework-neutral, so it works under any test runner.

- **`InMemoryEventStore`** stands in for a store in tests of the code that uses one. Given a codec it stores every
  event encoded, so a test through it also proves the codec and sees real `StoredBytes`. `Given` appends the history
  a test starts from, past every rule.
- **`EventCodecs.Problems(codec, samples)`** lists every way a codec falls short: a union case with no sample, or a
  sample that does not round-trip. Assert it is empty, with one sample per event.
- **`EventStoreConformance.Cases()`** is the contract of `IEventStore`. Every store adapter runs every case against
  its real backend through an `IEventStoreFixture`; an adapter's own tests cover only what the port cannot see, such
  as the stored format.

## Tracing

Stores emit spans on the `Spinneret.EventSourcing` activity source (`EventSourcingDiagnostics.ActivitySourceName`),
tagged with the stream and, on a write, its new version.

## Not built

Snapshots, cross-stream projections and a caller-owned transaction. A read model spanning streams would be eventually
consistent, fed from an outbox written by a stream participant.
