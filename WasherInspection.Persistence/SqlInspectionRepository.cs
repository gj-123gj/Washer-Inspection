using Dapper;
using Microsoft.Data.SqlClient;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Persistence;

public sealed class SqlInspectionRepository(string connectionString) : IInspectionRepository
{
    private readonly string _connectionString = connectionString;
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var builder = new SqlConnectionStringBuilder(_connectionString);
        var database = builder.InitialCatalog;
        if (string.IsNullOrWhiteSpace(database)) throw new InvalidOperationException("SQL Server 连接字符串必须指定数据库名 Initial Catalog/Database。");
        builder.InitialCatalog = "master";
        await using (var master = new SqlConnection(builder.ConnectionString))
        {
            await master.OpenAsync(cancellationToken);
            var safe = database.Replace("]", "]]", StringComparison.Ordinal);
            await master.ExecuteAsync(new CommandDefinition($"IF DB_ID(@Name) IS NULL EXEC('CREATE DATABASE [{safe}]')", new { Name = database }, cancellationToken: cancellationToken));
        }
        await using var connection = new SqlConnection(_connectionString); await connection.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(SchemaSql, cancellationToken: cancellationToken));
    }
    public async Task<long> InsertAsync(InspectionRecord record, CancellationToken cancellationToken = default)
    {
        const string sql = """
        INSERT INTO dbo.InspectionRecords(InspectionTime,ProductNumber,Verdict,ErrorCode,ElapsedMilliseconds,OuterDiameterPixels,InnerDiameterPixels,NutCount,InnerCircumferencePixels,InnerCircumferenceMillimeters,ScratchCount,Detail,ImagePath)
        OUTPUT INSERTED.Id VALUES(@InspectionTime,@ProductNumber,@Verdict,@ErrorCode,@ElapsedMilliseconds,@OuterDiameterPixels,@InnerDiameterPixels,@NutCount,@InnerCircumferencePixels,@InnerCircumferenceMillimeters,@ScratchCount,@Detail,@ImagePath);
        """;
        await using var connection = new SqlConnection(_connectionString);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(sql, new { record.InspectionTime, record.ProductNumber, Verdict = record.Verdict.ToString(), record.ErrorCode, record.ElapsedMilliseconds, record.OuterDiameterPixels, record.InnerDiameterPixels, record.NutCount, record.InnerCircumferencePixels, record.InnerCircumferenceMillimeters, record.ScratchCount, record.Detail, record.ImagePath }, cancellationToken: cancellationToken));
    }
    public async Task<IReadOnlyList<InspectionRecord>> QueryAsync(InspectionQuery query, CancellationToken cancellationToken = default)
    {
        var (where, args) = Filter(query); var sql = $"SELECT TOP (@Limit) Id,InspectionTime,ProductNumber,Verdict,ErrorCode,ElapsedMilliseconds,OuterDiameterPixels,InnerDiameterPixels,NutCount,InnerCircumferencePixels,InnerCircumferenceMillimeters,ScratchCount,Detail,ImagePath FROM dbo.InspectionRecords {where} ORDER BY InspectionTime DESC";
        args.Add("Limit", Math.Clamp(query.Limit, 1, 5000));
        await using var connection = new SqlConnection(_connectionString);
        var rows = await connection.QueryAsync<DbRecord>(new CommandDefinition(sql, args, cancellationToken: cancellationToken));
        return rows.Select(Map).ToArray();
    }
    public async Task<InspectionStatistics> GetStatisticsAsync(InspectionQuery query, CancellationToken cancellationToken = default)
    {
        var (where, args) = Filter(query); var sql = $"SELECT COUNT_BIG(*) Total, SUM(CASE WHEN Verdict='Ok' THEN CAST(1 AS BIGINT) ELSE 0 END) Ok, SUM(CASE WHEN Verdict='Ng' THEN CAST(1 AS BIGINT) ELSE 0 END) Ng, SUM(CASE WHEN Verdict='Error' THEN CAST(1 AS BIGINT) ELSE 0 END) Error FROM dbo.InspectionRecords {where}";
        await using var connection = new SqlConnection(_connectionString); var row = await connection.QuerySingleAsync<StatsRow>(new CommandDefinition(sql, args, cancellationToken: cancellationToken));
        return new InspectionStatistics(row.Total, row.Ok, row.Ng, row.Error);
    }
    private static (string, DynamicParameters) Filter(InspectionQuery q)
    {
        var clauses = new List<string>(); var args = new DynamicParameters();
        if (q.ProductNumber.HasValue) { clauses.Add("ProductNumber=@ProductNumber"); args.Add("ProductNumber", q.ProductNumber); }
        if (q.From.HasValue) { clauses.Add("InspectionTime>=@From"); args.Add("From", q.From); }
        if (q.To.HasValue) { clauses.Add("InspectionTime<=@To"); args.Add("To", q.To); }
        if (q.Verdict.HasValue) { clauses.Add("Verdict=@Verdict"); args.Add("Verdict", q.Verdict.ToString()); }
        return (clauses.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", clauses), args);
    }
    private static InspectionRecord Map(DbRecord x) => new() { Id = x.Id, InspectionTime = x.InspectionTime, ProductNumber = x.ProductNumber, Verdict = Enum.Parse<InspectionVerdict>(x.Verdict), ErrorCode = x.ErrorCode, ElapsedMilliseconds = x.ElapsedMilliseconds, OuterDiameterPixels = x.OuterDiameterPixels, InnerDiameterPixels = x.InnerDiameterPixels, NutCount = x.NutCount, InnerCircumferencePixels = x.InnerCircumferencePixels, InnerCircumferenceMillimeters = x.InnerCircumferenceMillimeters, ScratchCount = x.ScratchCount, Detail = x.Detail, ImagePath = x.ImagePath };
    private sealed class DbRecord { public long Id { get; set; } public DateTimeOffset InspectionTime { get; set; } public int ProductNumber { get; set; } public string Verdict { get; set; } = "Ng"; public int ErrorCode { get; set; } public double ElapsedMilliseconds { get; set; } public double? OuterDiameterPixels { get; set; } public double? InnerDiameterPixels { get; set; } public int NutCount { get; set; } public double? InnerCircumferencePixels { get; set; } public double? InnerCircumferenceMillimeters { get; set; } public int ScratchCount { get; set; } public string Detail { get; set; } = ""; public string ImagePath { get; set; } = ""; }
    private sealed class StatsRow { public long Total { get; set; } public long Ok { get; set; } public long Ng { get; set; } public long Error { get; set; } }
    private const string SchemaSql = """
    IF OBJECT_ID(N'dbo.InspectionRecords', N'U') IS NULL
    BEGIN
      CREATE TABLE dbo.InspectionRecords(
        Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_InspectionRecords PRIMARY KEY,
        InspectionTime DATETIMEOFFSET(3) NOT NULL, ProductNumber INT NOT NULL,
        Verdict NVARCHAR(10) NOT NULL, ErrorCode INT NOT NULL,
        ElapsedMilliseconds FLOAT NOT NULL, OuterDiameterPixels FLOAT NULL, InnerDiameterPixels FLOAT NULL,
        NutCount INT NOT NULL CONSTRAINT DF_InspectionRecords_NutCount DEFAULT 0,
        InnerCircumferencePixels FLOAT NULL,
        InnerCircumferenceMillimeters FLOAT NULL,
        ScratchCount INT NOT NULL, Detail NVARCHAR(1000) NOT NULL, ImagePath NVARCHAR(1024) NOT NULL);
      CREATE INDEX IX_InspectionRecords_Time ON dbo.InspectionRecords(InspectionTime DESC);
      CREATE INDEX IX_InspectionRecords_Product ON dbo.InspectionRecords(ProductNumber, InspectionTime DESC);
      CREATE INDEX IX_InspectionRecords_Verdict ON dbo.InspectionRecords(Verdict, InspectionTime DESC);
    END
    IF COL_LENGTH(N'dbo.InspectionRecords', N'NutCount') IS NULL
        ALTER TABLE dbo.InspectionRecords ADD NutCount INT NOT NULL CONSTRAINT DF_InspectionRecords_NutCount_Migration DEFAULT 0;
    IF COL_LENGTH(N'dbo.InspectionRecords', N'InnerCircumferencePixels') IS NULL
        ALTER TABLE dbo.InspectionRecords ADD InnerCircumferencePixels FLOAT NULL;
    IF COL_LENGTH(N'dbo.InspectionRecords', N'InnerCircumferenceMillimeters') IS NULL
        ALTER TABLE dbo.InspectionRecords ADD InnerCircumferenceMillimeters FLOAT NULL;
    """;
}
