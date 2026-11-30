using LoanTrail.Api.EventSourcing;
using LoanTrail.Domain;

namespace LoanTrail.Api.Applications;

public static class LoanEventTypes
{
    public static EventTypeRegistry Register(EventTypeRegistry registry) => registry
        .Register<ApplicationStarted>("ApplicationStarted")
        .Register<DocumentAttached>("DocumentAttached")
        .Register<ApplicationSubmitted>("ApplicationSubmitted")
        .Register<ApplicationWithdrawn>("ApplicationWithdrawn");
}
