using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Persistence;

public sealed class InMemoryInspectionRepository : IInspectionRepository
{
    private readonly object _sync = new(); private readonly List<InspectionRecord> _records = []; private long _id;
    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task<long> InsertAsync(InspectionRecord record, CancellationToken cancellationToken = default)
    {
        lock (_sync) { record.Id = ++_id; _records.Add(Clone(record)); return Task.FromResult(record.Id); }
    }
    public Task<IReadOnlyList<InspectionRecord>> QueryAsync(InspectionQuery query, CancellationToken cancellationToken = default)
    {
        lock (_sync) return Task.FromResult<IReadOnlyList<InspectionRecord>>(Apply(query).OrderByDescending(x => x.InspectionTime).Take(query.Limit).Select(Clone).ToArray());
    }
    public Task<InspectionStatistics> GetStatisticsAsync(InspectionQuery query, CancellationToken cancellationToken = default)
    {
        lock (_sync) { var rows = Apply(query).ToArray(); return Task.FromResult(new InspectionStatistics(rows.LongLength, rows.LongCount(x => x.Verdict == InspectionVerdict.Ok), rows.LongCount(x => x.Verdict == InspectionVerdict.Ng), rows.LongCount(x => x.Verdict == InspectionVerdict.Error))); }
    }
    private IEnumerable<InspectionRecord> Apply(InspectionQuery q) => _records.Where(x => (!q.ProductNumber.HasValue || x.ProductNumber == q.ProductNumber) && (!q.From.HasValue || x.InspectionTime >= q.From) && (!q.To.HasValue || x.InspectionTime <= q.To) && (!q.Verdict.HasValue || x.Verdict == q.Verdict));
    private static InspectionRecord Clone(InspectionRecord x) => new() { Id = x.Id, InspectionTime = x.InspectionTime, ProductNumber = x.ProductNumber, Verdict = x.Verdict, ErrorCode = x.ErrorCode, ElapsedMilliseconds = x.ElapsedMilliseconds, OuterDiameterPixels = x.OuterDiameterPixels, InnerDiameterPixels = x.InnerDiameterPixels, NutCount = x.NutCount, InnerCircumferencePixels = x.InnerCircumferencePixels, InnerCircumferenceMillimeters = x.InnerCircumferenceMillimeters, ScratchCount = x.ScratchCount, Detail = x.Detail, ImagePath = x.ImagePath };
}
