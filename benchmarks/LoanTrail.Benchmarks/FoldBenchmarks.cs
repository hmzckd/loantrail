using BenchmarkDotNet.Attributes;
using LoanTrail.Domain;

namespace LoanTrail.Benchmarks;

[MemoryDiagnoser]
public class FoldBenchmarks
{
    private IReadOnlyList<LoanEvent> events = [];

    [Params(10, 100, 1_000, 10_000)]
    public int Events { get; set; }

    [GlobalSetup]
    public void Setup() => events = DemoStream.Events(Guid.CreateVersion7(), Events);

    [Benchmark]
    public LoanState Fold() => LoanApplication.Fold(events);
}
