# Spinneret

**Spin up your .NET app.**

A *spinneret* is the organ a spider uses to spin its web — different silks for different jobs, woven together. Spinneret is that organ for .NET: small, sharply focused packages that spin the threads a serious application hangs from.

| Package | What it spins |
|---|---|
| `Spinneret.Functional` | `Result` with `Match`/`Map`/`Bind` combinators and an awaitable `TaskResult` |
| `Spinneret.Mediator` | Request dispatch with declarative, tag-invalidated caching and pipeline behaviors |
| `Spinneret.Parsing` | Parse-don't-validate boundaries with localizable property errors |
| `Spinneret.Queue` | Durable command queue — the app owns the retry policy per command |
| `Spinneret.Queue.Sql` | A transactional outbox in your own database, with in-host delivery and dead letters |
| `Spinneret.Queue.Mssql` | SQL Server storage for `Spinneret.Queue.Sql` |
| `Spinneret.Queue.Postgres` | PostgreSQL storage for `Spinneret.Queue.Sql` |
| `Spinneret.Queue.CloudTasks` | Google Cloud Tasks delivery with OIDC-authenticated dispatch, direct or over a SQL outbox |
| `Spinneret.Queue.Firestore` | Firestore-backed dead-letter store for any queue |
| `Spinneret.Scheduler` | Recurring jobs declared in code, installed idempotently at startup |
| `Spinneret.Scheduler.Firestore` | Firestore-backed scheduling with transactional dispatch |
| `Spinneret.Scheduler.AspNetCore` | HTTP trigger that sweeps due jobs once per request |
| `Spinneret.Scheduler.Sql` | Relational scheduling, dispatched onto the SQL outbox in the same transaction |
| `Spinneret.Scheduler.Mssql` | SQL Server storage for `Spinneret.Scheduler.Sql` |
| `Spinneret.Scheduler.Postgres` | PostgreSQL storage for `Spinneret.Scheduler.Sql` |
| `Spinneret.EventSourcing` | Event-sourced aggregates as deciders, with versioned codecs and a storage-neutral store |
| `Spinneret.EventSourcing.Firestore` | Firestore event store committing read models and an outbox with each append |
| `Spinneret.EventSourcing.Testing` | In-memory event store and the conformance cases every store adapter passes |
| `Spinneret.ViewModel` | MVVM for Blazor: typed two-way bindings with validation state |
| `Spinneret.View` | Blazor views that resolve their view model from DI |

Errors are values. Boundaries parse, they don't validate. Your app owns its behavior — a typo fails the host at boot, not a delivery at 2 a.m. Infrastructure is a seam.

Full documentation, examples, and the rest of the web: **[github.com/spinneret-net/spinneret](https://github.com/spinneret-net/spinneret)**

MIT licensed. Spin freely.
