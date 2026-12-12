# Spinneret.EventSourcing

Event-sourced aggregates written as deciders: an aggregate is a fold (`Initial` and `Evolve`) plus pure decide
functions, and an event store appends what a decision answers. The package holds the model and the storage-neutral
port; a store adapter such as [`Spinneret.EventSourcing.Firestore`](event-sourcing-firestore.md) implements it.

Use it for shared data whose every change others must see and be able to undo. It is not a general persistence
layer: without a snapshot every write folds the whole stream, and a decision view or a history always reads it.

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

`ExecuteAsync` folds the stream (or takes its snapshot), asks the decision, and appends what it decided together with the read models, all in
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

## The write side

A decision that validates reads state folded from the stream's events by the aggregate's own `Evolve`, never a read
model: a read model is behind, shaped for a screen, and the read side's to change. Resolve who acts and their access
from `LoadAsync`, and let the decision check them again against the state it is handed.

- **A change that checks nothing may append without deciding on state.** The port has no blind append yet; add one
  when a change needs it.
- **Keep the state to what every decision reads.** A decision that needs more, such as the content an edit replaced,
  folds a view of its own (below) rather than the state carrying it for every write.

### Snapshots

Given an `IStateCodec<TState>`, a store keeps the state with the stream and hands a decision that instead of folding
every event, so a write costs the same however long its stream is. A snapshot is a cache of the fold, never a record:
the store trusts one only while its codec's `Version` matches, and folds the events otherwise. Bump `Version` whenever
the state or its encoding changes shape; a bump costs one full fold per stream, on its next write. Derive from
`JsonStateCodec<TState>`, encoding with an exhaustive switch over the state union.

### Decision views

A decision that needs more than the state holds gets a view folded from the stream's events in the same write:

```csharp
public sealed record TaskEdits(ImmutableDictionary<Guid, string> TitleBefore, string Title) : IDecisionView<TaskEdits, TaskEvent>
{
    public static TaskEdits Initial => new([], "");

    public TaskEdits Evolve(Recorded<TaskEvent> recorded) => recorded.Event switch { … };
}

await store.ExecuteAsync<TaskEdits, TaskError>(key, (task, edits) => TaskDecisions.Undo(task, edits, editId), ct);
```

It reads the whole history, so keep it to the decisions that need it.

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

## Stream alarms

A client writing in a loop could grow a stream without end. Nothing refuses it, since a write costs the same however
long its stream is, but reading its whole history does not: a store given a `StreamAlarm` logs an error once, on the
write that takes a stream past a number of events or stored bytes. The store reports each stream's
`Versioned.StoredBytes` as it encodes it.

## Testing — `Spinneret.EventSourcing.Testing`

Framework-neutral, so it works under any test runner.

- **`InMemoryEventStore`** stands in for a store in tests of the code that uses one. Given a codec it stores every
  event encoded, so a test through it also proves the codec and sees real `StoredBytes`; given a state codec, every
  state it hands out has been through it, as a snapshot is. `Given` appends the history a test starts from, past
  every rule.
- **`StateCodecs.Problems(codec, samples)`** does for a state codec what `EventCodecs.Problems` does for events, with
  one sample per case of the state union.
- **`Projections.Problems(history, evolve, toDocument, fromDocument)`** lists every point of a history where a read
  model applied to its stored document drifts from the whole history folded at once: what a document loses, the
  next write builds on without.
- **`EventCodecs.Problems(codec, samples)`** lists every way a codec falls short: a union case with no sample, or a
  sample that does not round-trip. Assert it is empty, with one sample per event.
- **`EventStoreConformance.Cases()`** is the contract of `IEventStore`. Every store adapter runs every case against
  its real backend through an `IEventStoreFixture`; an adapter's own tests cover only what the port cannot see, such
  as the stored format.

## Tracing

Stores emit spans on the `Spinneret.EventSourcing` activity source (`EventSourcingDiagnostics.ActivitySourceName`),
tagged with the stream and, on a write, its new version.

## Not built

A blind append, cross-stream projections and a caller-owned transaction. A read model spanning streams would be eventually
consistent, fed from an outbox written by a stream participant.
