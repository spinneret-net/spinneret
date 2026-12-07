using System.Diagnostics;

namespace Spinneret.EventSourcing;

public static class EventSourcingDiagnostics
{
    public const string ActivitySourceName = "Spinneret.EventSourcing";

    public static readonly ActivitySource Source = new(ActivitySourceName);
}
