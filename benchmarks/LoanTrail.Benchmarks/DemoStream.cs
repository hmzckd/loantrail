using LoanTrail.Domain;

namespace LoanTrail.Benchmarks;

public static class DemoStream
{
    public static IReadOnlyList<LoanEvent> Events(Guid applicationId, int count)
    {
        var applicant = new Applicant("Ayşe", "Yılmaz", "10000000146", "ayse@example.com", 60_000m);
        var events = new List<LoanEvent> { new ApplicationStarted(applicationId, applicant, 200_000m, 24) };
        for (var i = 1; i < count; i++)
        {
            var type = i % 2 == 0 ? DocumentType.Identity : DocumentType.IncomeProof;
            events.Add(new DocumentAttached(type, $"belge-{i}.pdf"));
        }

        return events;
    }
}
