using BenchmarkDotNet.Attributes;
using LoanTrail.Api.Applications;
using LoanTrail.Api.EventSourcing;

namespace LoanTrail.Benchmarks;

[MemoryDiagnoser]
public class LoadBenchmarks
{
    private BenchmarkDatabase database = null!;
    private LoanApplicationHandler handler = null!;
    private Guid applicationId;

    [Params(10, 100, 1_000, 10_000)]
    public int Events { get; set; }

    [GlobalSetup]
    public async Task SetupAsync()
    {
        database = await BenchmarkDatabase.CreateAsync();
        applicationId = Guid.CreateVersion7();
        await database.Store.AppendAsync(
            applicationId,
            expectedVersion: 0,
            DemoStream.Events(applicationId, Events).ToList<object>(),
            new EventMetadata("benchmark", "benchmark"),
            CancellationToken.None);
        handler = new LoanApplicationHandler(database.Store);
    }

    [GlobalCleanup]
    public async Task CleanupAsync() => await database.DisposeAsync();

    [Benchmark]
    public async Task<int> Load() => (await handler.LoadAsync(applicationId, CancellationToken.None)).Version;
}
