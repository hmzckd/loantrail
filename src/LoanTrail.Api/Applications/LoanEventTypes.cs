using LoanTrail.Api.EventSourcing;
using LoanTrail.Domain;

namespace LoanTrail.Api.Applications;

public static class LoanEventTypes
{
    public static EventTypeRegistry Register(EventTypeRegistry registry) => registry
        .Register<ApplicationStarted>("ApplicationStarted", schemaVersion: 2)
        .Upcast("ApplicationStarted", fromVersion: 1, LoanEventUpcasters.SplitFullName)
        .Register<DocumentAttached>("DocumentAttached")
        .Register<ApplicationSubmitted>("ApplicationSubmitted")
        .Register<ApplicationWithdrawn>("ApplicationWithdrawn")
        .Register<CreditScoreRecorded>("CreditScoreRecorded")
        .Register<ApplicationReferred>("ApplicationReferred")
        .Register<ApplicationApproved>("ApplicationApproved")
        .Register<ApplicationRejected>("ApplicationRejected")
        .Register<PersonalDataErased>("PersonalDataErased");
}
