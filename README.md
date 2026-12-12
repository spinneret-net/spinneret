<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/logo-dark.svg">
    <img src="docs/logo-light.svg" width="440" alt="Spinneret">
  </picture>
</p>

<h3 align="center">Spin up your .NET app.</h3>

<p align="center">
  <a href="https://www.nuget.org/packages?q=Spinneret"><img src="https://img.shields.io/nuget/v/Spinneret.Functional.svg?label=nuget&color=6366F1" alt="NuGet"></a>
  <img src="https://img.shields.io/badge/.NET-11.0-6366F1" alt=".NET 11">
  <img src="https://img.shields.io/badge/license-MIT-F59E0B" alt="MIT">
</p>

---

A **spinneret** is the organ a spider uses to spin its web. It doesn't extrude one thread — it produces different silks for different jobs: dragline for the frame, radials that carry every signal, sticky spiral to catch what flies in, egg-sac silk to keep things safe until they hatch.

**Spinneret** is that organ for .NET: small, sharply focused packages that spin the threads a serious application hangs from — results, requests, validation, queues, schedules, event-sourced aggregates, and a Blazor MVVM layer. Infrastructure-specific implementations stay at the edges. Use one thread, or weave them all.

## Why Spinneret

Utility libraries tend to be junk drawers. Spinneret is the opposite: every package is small enough to read in one sitting, and the whole library is built around a few consistent principles.

- **Errors are values.** `Result<TOk, TError>` flows through parsing, mediation, and queue delivery. Exceptions are reserved for the exceptional.
- **Parse, don't validate.** A boundary produces a typed model or a complete, localizable list of property errors — never a half-trusted DTO.
- **Your app owns its behavior.** Retry policy is code on the command type, not YAML in a cloud console. A typo fails the host at boot, not a delivery at 2 a.m.
- **A wait is not a failure.** Deferred work is re-enqueued without burning retry attempts. Dead letters are for the truly dead.
- **Infrastructure is a seam.** Core packages are provider-agnostic; Cloud Tasks, SQL Server, PostgreSQL and Firestore adapters live in separate packages, composed one choice at a time. Changing infrastructure means swapping a package, not rewriting your app.

## Packages

Pick the core package for what you need, then add one package per piece of infrastructure.

**Foundations**

| Package | What it does |
|---|---|
| `Spinneret.Functional` | `Result` with `Match`/`Map`/`Bind` and an awaitable `TaskResult`. Every other package builds on it. |
| `Spinneret.Mediator` | In-process request dispatch, with declarative caching invalidated by tags. |
| `Spinneret.Parsing` | Turns input into a typed model, or into the full list of localized property errors. |

**Queue**

| Package | What it does |
|---|---|
| `Spinneret.Queue` | A durable command queue. Each command type declares its own retry policy: attempts, backoff, channel and dead-lettering. |
| `Spinneret.Queue.Sql` | Queue storage in your own database: a transactional outbox, in-host delivery and dead letters. Shared ADO.NET base; add a dialect package below. |
| `Spinneret.Queue.Mssql` | SQL Server dialect for `Spinneret.Queue.Sql`. |
| `Spinneret.Queue.Postgres` | PostgreSQL dialect for `Spinneret.Queue.Sql`. |
| `Spinneret.Queue.CloudTasks` | Delivery through Google Cloud Tasks, with an OIDC-authenticated dispatch endpoint. Enqueues go straight to Cloud Tasks or are relayed from a SQL outbox. |
| `Spinneret.Queue.Firestore` | Dead letters stored in Firestore. Works with any queue setup. |

**Scheduler**

| Package | What it does |
|---|---|
| `Spinneret.Scheduler` | Recurring jobs declared in code on cron schedules, installed at startup and swept on a timer. |
| `Spinneret.Scheduler.Sql` | Job storage in your own database. Due jobs are dispatched onto the SQL outbox in the same transaction. Shared ADO.NET base; add a dialect package below. |
| `Spinneret.Scheduler.Mssql` | SQL Server dialect for `Spinneret.Scheduler.Sql`. |
| `Spinneret.Scheduler.Postgres` | PostgreSQL dialect for `Spinneret.Scheduler.Sql`. |
| `Spinneret.Scheduler.Firestore` | Job storage in Firestore, dispatched transactionally. |
| `Spinneret.Scheduler.AspNetCore` | An authorized endpoint that runs one sweep per request, for hosts woken by an external cron instead of a timer. |

**Event sourcing**

| Package | What it does |
|---|---|
| `Spinneret.EventSourcing` | Aggregates as deciders: a pure fold and pure decisions, versioned event codecs, snapshots, decision views, stream alarms and a storage-neutral store. |
| `Spinneret.EventSourcing.Firestore` | The store in Firestore. Each append commits with its read models and any participant, such as an outbox row, in one transaction. |
| `Spinneret.EventSourcing.Testing` | An in-memory store, a codec round-trip check, and the conformance cases every store adapter passes. |

**Blazor**

| Package | What it does |
|---|---|
| `Spinneret.ViewModel` | MVVM for Blazor: bindable view models, two-way bindings with conversion and validation state, row collections and nested view models. |
| `Spinneret.View` | `ViewBase<T>` components that resolve their view model from DI, with lifecycle state and app-wide refresh. |

## Spinning up

```sh
dotnet add package Spinneret.Mediator
```

```csharp
services.AddMediator([typeof(Program).Assembly]);
```

Packages that need wiring expose an `Add*` call; discovery happens once at startup, never at runtime.

Default services are registered with `TryAdd`, so your own implementation (say a custom `IQueuePayloadSerializer` or `IDeadLetterWriter`) always wins: registered before the package's `Add*` call, the default is never added at all; registered after, yours shadows the default, since the container resolves the last registration.

### The dragline — `Spinneret.Functional`

Failures travel the same thread as successes, so nothing falls off the web:

```csharp
public Result<Employee, PromotionError> Promote(Employee employee) =>
    Result.FromNullable(employee.Manager, () => PromotionError.NoManager)
        .Bind(manager => manager.CanApprove
            ? Result.Ok<Employee, PromotionError>(employee with { Level = employee.Level + 1 })
            : Result.Error<Employee, PromotionError>(PromotionError.NotAuthorized));

// Exactly one place decides what an error looks like at the edge:
return result.Match<IResult>(
    employee => Results.Ok(employee),
    error => Results.UnprocessableEntity(error));
```

### The radials — `Spinneret.Mediator`

Requests are records, handlers are classes, and caching is a declaration — with tag-based invalidation so writes shake exactly the threads that matter:

```csharp
[Cache(seconds: 300, CacheTag.Employees)]
public record GetEmployees : IRequest<IReadOnlyList<EmployeeDto>>;

[InvalidateCache(CacheTag.Employees)]
public record AddEmployee(string Name) : IRequest<Unit>;

public class GetEmployeesHandler : IRequestHandler<GetEmployees, IReadOnlyList<EmployeeDto>>
{
    public Task<IReadOnlyList<EmployeeDto>> Handle(GetEmployees request, CancellationToken ct) => …;
}

var employees = await mediator.Send(new GetEmployees());   // cached, request-coalesced
await mediator.Send(new AddEmployee("Charlotte"));         // …and now it isn't
```

Concurrent identical requests share one in-flight task, so a cache miss costs one execution, not one per caller. The request object is the cache key, so cached request types need value equality — records, as above. Cache declarations are validated when `AddMediator` runs, so a bad tag or duration fails the host at boot.

Every `Send` emits a span on the `Spinneret.Mediator` source, tagged with whether the response came from the cache — so a trace explains an absent handler rather than leaving a gap.

Cross-cutting concerns — auditing, metrics, logging — hang on a behavior that wraps every send:

```csharp
public sealed class AuditBehavior(IAuditLog audit) : IMediatorBehavior
{
    public async Task<TResponse> Handle<TResponse>(IRequest<TResponse> request, Func<Task<TResponse>> next, CancellationToken ct)
    {
        if (request is not ICommand) return await next();
        await audit.Begin(request, ct);
        var response = await next();
        await audit.Complete(response, ct);
        return response;
    }
}

services.AddMediator([typeof(Program).Assembly])
        .AddMediatorBehavior<AuditBehavior>();
```

Behaviors run in registration order, the first registered outermost, and inside the send's span — so `Activity.Current` is the span of that very send, and a nested send's parent is the outer one. They wrap the cache path too: a cached request still passes through, so decide on the request, not the response. `ResultIntrospection` in `Spinneret.Functional` reads a boxed `Result` at runtime for exactly this kind of code.

### The sticky spiral — `Spinneret.Parsing`

The boundary catches *everything* wrong with the input in a single pass and hands back either a fully typed model or every property error at once — ready to localize, ready to bind to a form:

```csharp
var result = parser.Parse(dto, p => new CreateEmployee(
    Name:  p.Require(x => x.Name),
    Email: p.Require(x => x.Email, Email.Parse),        // any Result-returning parser plugs in
    Rate:  p.Optional(x => x.Rate, EmploymentRate.Parse)));
```

`Spinneret.ViewModel` reuses the same parser against view models, binding each error to the field that caused it — one validation model from HTTP edge to form field.

### The egg sac — `Spinneret.Queue`

Commands are mediator requests with a delivery policy *on the type*. The policy is parsed at boot, so a typo fails the host, not a 3 a.m. delivery:

```csharp
[QueuePolicy(Channel = "fortnox", MaxAttempts = 8,
             MinBackoff = "00:00:30", OnExhausted = ExhaustedAction.DeadLetter)]
public record PushEmployeeToFortnox(Guid EmployeeId) : IRequest<Unit>;

await queue.Enqueue(new PushEmployeeToFortnox(employee.Id));
```

Handlers speak a failure *vocabulary*, not a boolean:

```csharp
// Never going to work — dead-letter immediately, retrying is pointless:
throw new QueueHandlerPermanentException("Employee no longer exists.");

// Rate-limited — re-enqueue later WITHOUT consuming a retry attempt:
throw new QueueHandlerRetryAfterException(TimeSpan.FromMinutes(10));
```

The queue is composed from a *storage* — where messages wait — and a *delivery* — how they reach their handlers — while the core queue owns delivery semantics. A SQL storage (`Spinneret.Queue.Mssql` or `Spinneret.Queue.Postgres`) keeps messages in an outbox in your own database, so an enqueue commits with the business write that caused it and a delivery's writes commit with its outcome. In-host workers drain it, or a relay forwards it to Google Cloud Tasks (`Spinneret.Queue.CloudTasks`), which can also be used on its own. The application-facing queue API stays the same whichever you compose:

```csharp
services.AddQueue(q => q
    .AddRequestAssemblies(typeof(PushEmployeeToFortnox).Assembly)
    .UseMssqlStorage(config)          // the outbox — or .UsePostgresStorage(config)
    .UseCloudTasksDelivery(config));  // or .UseInHostDelivery(config)
```

Work keeps its trace across the hop: the envelope carries W3C trace context, so a message is processed — and dead-lettered — in the trace of whatever enqueued it, however many retries later. A dead letter records that trace id, which turns "what caused this failure?" into one log query. See **[Tracing](docs/queue.md#tracing)**.

Dead letters need a store the delivery does not always provide: a SQL storage writes them to a table in the same database, inside the delivery's transaction, while Cloud Tasks on its own has nowhere to put them, so `Spinneret.Queue.Firestore` supplies a Firestore-backed writer. It depends on the core queue rather than any delivery, so it composes with any queue. Setup for each package — configuration, infrastructure, Terraform and the local emulator — is documented per package under **[docs/](docs/README.md)**.

### The nightly respin — `Spinneret.Scheduler`

A recurring job is an interface, not infrastructure. Register it in DI and it installs itself idempotently at startup:

```csharp
public class RemindProjectMonthClose : IRecurringJob<Unit>
{
    public string Key => "project-month-close-reminder";
    public Schedule Schedule => Schedule.Cron("0 3 * * *", "Europe/Stockholm");
    public IRequest<Unit> CreateRequest() => new SendMonthCloseReminders();
}
```

Or inline, where a class would be noise:

```csharp
services.AddRecurringJob(
    "project-month-close-reminder",
    Schedule.Cron("0 3 * * *", "Europe/Stockholm"),
    () => new SendMonthCloseReminders());
```

Schedules are cron expressions — five fields, or six to schedule to the second — evaluated in an explicit IANA time zone, so a slot keeps its wall-clock time across DST. The zone travels with the schedule in its canonical string form (`cron:Europe/Stockholm:0 3 * * *`), which is how a schedule is persisted and how `Schedule.Parse` reads one back. Times are plain `DateTimeOffset`: the scheduler packages take no date/time dependency, so they never impose one on you.

To vary the cadence per environment, read the expression from configuration where the job is declared — staging sweeps every five minutes, production runs at 03:00, and the declaration is still the one place the schedule is decided:

```csharp
services.AddRecurringJob(
    "project-month-close-reminder",
    Schedule.Parse(builder.Configuration["Jobs:MonthClose"]!),
    () => new SendMonthCloseReminders());
```

A job class does the same by injecting whatever it already binds — `public Schedule Schedule => Schedule.Parse(options.Value.Schedule);`. Occurrences arrive only as promptly as the provider's dispatch sweep runs.

Deleting a job from code does **not** stop it. Its definition is durable, so it keeps dispatching with nothing left in the codebase to explain it. Retire the key to remove it:

```csharp
services.RetireRecurringJob("project-month-close-reminder");
```

The installer unregisters retired keys alongside installing the declared ones — so the removal travels with the deploy and shows up in review. Leave the line in for at least one full deploy: while old instances are still running they re-install the job, and the retirement only wins once the last one is gone. Retiring is idempotent and never touches one-shot jobs. Registering two jobs under one key, or declaring and retiring the same key, fails startup rather than silently dropping a job.

Installing happens in the background and retries with capped, jittered backoff until it succeeds, so a store that is briefly unreachable costs a short delay rather than a missing job — a single always-on host would otherwise carry that gap until its next restart. Startup is never held up by it, and each job stops being retried as soon as it is installed: this is a retry, not a reconciliation loop, so two revisions never fight over a definition during a rolling deploy. Running many instances needs no coordination — registration is idempotent and guarded by the store (the job key is the primary key in SQL Server and PostgreSQL, and the document id in Firestore), so ten instances asserting the same job converge on one job.

The scheduler itself is infrastructure-agnostic. `Spinneret.Scheduler.Firestore` provides Firestore-backed scheduling, while `Spinneret.Scheduler.Mssql` and `Spinneret.Scheduler.Postgres` keep jobs beside the SQL outbox and commit each due job's booking with its enqueue. The job declaration and application-facing scheduling model stay the same, composed with `services.AddScheduler(s => s.UseMssqlStorage(config).UseInHostSweeper())`. Firestore scheduling depends only on the core queue, so it runs with any queue composition; SQL scheduling needs the queue's storage in the same database, whichever delivery drains it. What each package needs is documented per package under **[docs/](docs/README.md)**.

### The silk record — `Spinneret.EventSourcing`

Shared data that others must see change, and be able to undo, is kept as the events that changed it. An aggregate is a fold and a set of pure decisions; the store folds the stream, asks the decision, and appends what it answers — with the read models, in one transaction:

```csharp
public static Decision<TaskEvent, TaskError> Complete(Versioned<TaskState> task, long expectedVersion) =>
    task.State switch
    {
        _ when task.Version != expectedVersion => TaskError.ChangedMeanwhile,   // refuse
        Done => [],                                                           // change nothing
        Open => [new Completed()]                                             // append
    };

var result = await store.ExecuteAsync<TaskError>(key, task => Complete(task, version), ct);
```

Read models fold the same events on their own and never see the aggregate's state, so the write side and the read side change shape independently. See **[event-sourcing.md](docs/event-sourcing.md)** and **[event-sourcing-firestore.md](docs/event-sourcing-firestore.md)**.

### The hub — `Spinneret.View` + `Spinneret.ViewModel`

Blazor components that receive a view model from DI instead of building their own state, with an explicit lifecycle and app-wide refresh coordination. Wire it up once:

```csharp
services.AddMvvm(o =>  // Scans views, auto-registers view models
    o.Assemblies.Add(typeof(Program).Assembly));
```

Then a view is a component that inherits its view model:

```razor
@inherits ViewBase<EmployeesViewModel>

@if (State == ViewState.Initialized)
{
    <input @bind="ViewModel.SearchText" />
}
```

View models are plain `INotifyPropertyChanged` classes with typed two-way bindings, conversion errors that land in a validation state, nested view models, and observable row collections — MVVM as you know it, wired for Blazor's render model. A binding converts on the way in and formats on the way out, and a value the converter rejects becomes a validation error on exactly that field:

```csharp
var rate = Binding.Create(ViewModel, x => x.Rate, EmploymentRate.Parse);
```

```razor
<input value="@rate.GetValue()" @onchange="e => rate.SetValue((string)e.Value!)" />
<span>@rate.GetError()</span>
```

## Anatomy

Each thread stands alone; together they make a web. The core packages remain provider-agnostic — provider-specific packages such as `.CloudTasks`, `.Mssql`, `.Postgres` and `.Firestore` keep infrastructure concerns at the edges.

Storage, delivery, dead letters, schedule storage and trigger are separate choices, each made once:

```csharp
services.AddQueue(q => q
    .AddRequestAssemblies(typeof(SyncCustomer).Assembly)
    .UseMssqlStorage(config)       // messages wait in an outbox table in your database
    .UseInHostDelivery(config));   // a worker in this host polls the outbox and runs handlers
services.AddScheduler(s => s
    .UseFirestoreStorage(config)   // job definitions and next due times live in Firestore
    .UseInHostSweeper());          // a timer in this host enqueues due jobs every 15 s
```

A SQL storage is the outbox; in-host workers drain it, or a relay forwards it to Cloud Tasks. Without a storage, Cloud Tasks is called directly — it stores nothing you can query, so its dead letters live in Firestore. The `.Firestore` packages depend only on the provider-agnostic core, so they compose with any queue. A combination that cannot work — in-host delivery with no storage, two deliveries, two storages — fails at registration, naming the reason; a SQL scheduler beside a queue stored elsewhere fails as the host starts, since the two can be registered in either order.

The trigger is likewise independent of where jobs are stored. `UseInHostSweeper()` runs a timer inside the host; `Spinneret.Scheduler.AspNetCore` exposes an authorized endpoint instead, for a host that scales to zero and has no thread of its own to tick. Both drive the same `ISchedulerSweep`. See **[docs/](docs/README.md)** for the combinations and their guarantees.

```mermaid
graph BT
  Functional["Spinneret.Functional"]
  Parsing["Spinneret.Parsing"] --> Functional
  Mediator["Spinneret.Mediator"] --> Functional
  Queue["Spinneret.Queue"] --> Mediator & Functional
  QueueSql["Spinneret.Queue.Sql"] --> Queue
  QueueMssql["Spinneret.Queue.Mssql"] --> QueueSql
  QueuePostgres["Spinneret.Queue.Postgres"] --> QueueSql
  QueueCloudTasks["Spinneret.Queue.CloudTasks"] --> Queue
  QueueFirestore["Spinneret.Queue.Firestore"] --> Queue
  Scheduler["Spinneret.Scheduler"] --> Mediator
  SchedulerFirestore["Spinneret.Scheduler.Firestore"] --> Scheduler & Queue
  SchedulerSql["Spinneret.Scheduler.Sql"] --> Scheduler & QueueSql
  SchedulerMssql["Spinneret.Scheduler.Mssql"] --> SchedulerSql & QueueMssql
  SchedulerPostgres["Spinneret.Scheduler.Postgres"] --> SchedulerSql & QueuePostgres
  SchedulerAspNetCore["Spinneret.Scheduler.AspNetCore"] --> Scheduler
  EventSourcing["Spinneret.EventSourcing"] --> Functional
  EventSourcingFirestore["Spinneret.EventSourcing.Firestore"] --> EventSourcing
  EventSourcingTesting["Spinneret.EventSourcing.Testing"] --> EventSourcing
  ViewModel["Spinneret.ViewModel"] --> Functional & Parsing
  View["Spinneret.View"] --> ViewModel
```

## Why "Spinneret"?

Because the pun was sitting right there: spiders spin webs, and this spins up **.NET** web apps.

But the metaphor holds past the first laugh. A spinneret produces *different* silks from *one* organ — structural thread, signal thread, capture thread, protective thread — and a spider combines them into something far stronger than any single strand. That's the design here: small specialized packages, a consistent set of principles, woven together.

**Is it web-scale?** It is literally a web.

## License

MIT. Spin freely.
