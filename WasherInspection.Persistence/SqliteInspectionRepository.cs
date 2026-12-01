using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;
using WasherInspectionCodex.Core;

namespace WasherInspectionCodex.Persistence;

public sealed class SqliteInspectionRepository
    : IInspectionRepository
{
    private readonly string _databasePath;
    private readonly string _connectionString;

    public SqliteInspectionRepository(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("SQLite 数据库路径不能为空。", nameof(databasePath));

        _databasePath = Path.GetFullPath(databasePath);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true,
            DefaultTimeout = 5
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(_databasePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        await using var connection = await OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(SchemaSql, cancellationToken: cancellationToken));
        await EnsureColumnAsync(connection, "NutCount", "INTEGER NOT NULL DEFAULT 0", cancellationToken);
        await EnsureColumnAsync(connection, "InnerCircumferencePixels", "REAL NULL", cancellationToken);
        await EnsureColumnAsync(connection, "InnerCircumferenceMillimeters", "REAL NULL", cancellationToken);
    }

    public async Task<long> InsertAsync(InspectionRecord record, CancellationToken cancellationToken = default)
    {
        const string sql = """
        INSERT INTO InspectionRecords(
            InspectionTime, ProductNumber, Verdict, ErrorCode, ElapsedMilliseconds,
            OuterDiameterPixels, InnerDiameterPixels, NutCount, InnerCircumferencePixels, InnerCircumferenceMillimeters, ScratchCount, Detail, ImagePath)
        VALUES(
            @InspectionTime, @ProductNumber, @Verdict, @ErrorCode, @ElapsedMilliseconds,
            @OuterDiameterPixels, @InnerDiameterPixels, @NutCount, @InnerCircumferencePixels, @InnerCircumferenceMillimeters, @ScratchCount, @Detail, @ImagePath);
        SELECT last_insert_rowid();
        """;

        await using var connection = await OpenAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<long>(new CommandDefinition(sql, new
        {
            InspectionTime = ToStorageTime(record.InspectionTime),
            record.ProductNumber,
            Verdict = record.Verdict.ToString(),
            record.ErrorCode,
            record.ElapsedMilliseconds,
            record.OuterDiameterPixels,
            record.InnerDiameterPixels,
            record.NutCount,
            record.InnerCircumferencePixels,
            record.InnerCircumferenceMillimeters,
            record.ScratchCount,
            record.Detail,
            record.ImagePath
        }, cancellationToken: cancellationToken));
    }

    public async Task<IReadOnlyList<InspectionRecord>> QueryAsync(InspectionQuery query, CancellationToken cancellationToken = default)
    {
        var (where, args) = Filter(query);
        args.Add("Limit", Math.Clamp(query.Limit, 1, 5000));
        var sql = $"""
        SELECT Id, InspectionTime, ProductNumber, Verdict, ErrorCode, ElapsedMilliseconds,
               OuterDiameterPixels, InnerDiameterPixels, NutCount, InnerCircumferencePixels, InnerCircumferenceMillimeters, ScratchCount, Detail, ImagePath
        FROM InspectionRecords {where}
        ORDER BY InspectionTime DESC
        LIMIT @Limit;
        """;

        await using var connection = await OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<DbRecord>(new CommandDefinition(sql, args, cancellationToken: cancellationToken));
        return rows.Select(Map).ToArray();
    }

    public async Task<InspectionStatistics> GetStatisticsAsync(InspectionQuery query, CancellationToken cancellationToken = default)
    {
        var (where, args) = Filter(query);
        var sql = $"""
        SELECT COUNT(*) AS Total,
               COALESCE(SUM(CASE WHEN Verdict='Ok' THEN 1 ELSE 0 END), 0) AS Ok,
               COALESCE(SUM(CASE WHEN Verdict='Ng' THEN 1 ELSE 0 END), 0) AS Ng,
               COALESCE(SUM(CASE WHEN Verdict='Error' THEN 1 ELSE 0 END), 0) AS Error
        FROM InspectionRecords {where};
        """;

        await using var connection = await OpenAsync(cancellationToken);
        var row = await connection.QuerySingleAsync<StatsRow>(new CommandDefinition(sql, args, cancellationToken: cancellationToken));
        return new InspectionStatistics(row.Total, row.Ok, row.Ng, row.Error);
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            await connection.ExecuteAsync(new CommandDefinition("PRAGMA busy_timeout=5000;", cancellationToken: cancellationToken));
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task EnsureColumnAsync(SqliteConnection connection, string name, string definition, CancellationToken cancellationToken)
    {
        var exists = await connection.ExecuteScalarAsync<long>(new CommandDefinition(
            "SELECT COUNT(*) FROM pragma_table_info('InspectionRecords') WHERE name=@Name;",
            new { Name = name },
            cancellationToken: cancellationToken));
        if (exists == 0)
            await connection.ExecuteAsync(new CommandDefinition(
                $"ALTER TABLE InspectionRecords ADD COLUMN {name} {definition};",
                cancellationToken: cancellationToken));
    }

    private static (string Where, DynamicParameters Args) Filter(InspectionQuery query)
    {
        var clauses = new List<string>();
        var args = new DynamicParameters();
        if (query.ProductNumber.HasValue) { clauses.Add("ProductNumber=@ProductNumber"); args.Add("ProductNumber", query.ProductNumber.Value); }
        if (query.From.HasValue) { clauses.Add("InspectionTime>=@From"); args.Add("From", ToStorageTime(query.From.Value)); }
        if (query.To.HasValue) { clauses.Add("InspectionTime<=@To"); args.Add("To", ToStorageTime(query.To.Value)); }
        if (query.Verdict.HasValue) { clauses.Add("Verdict=@Verdict"); args.Add("Verdict", query.Verdict.Value.ToString()); }
        return (clauses.Count == 0 ? string.Empty : "WHERE " + string.Join(" AND ", clauses), args);
    }

    private static string ToStorageTime(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    private static InspectionRecord Map(DbRecord row) => new()
    {
        Id = row.Id,
        InspectionTime = DateTimeOffset.Parse(row.InspectionTime, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        ProductNumber = row.ProductNumber,
        Verdict = Enum.Parse<InspectionVerdict>(row.Verdict),
        ErrorCode = row.ErrorCode,
        ElapsedMilliseconds = row.ElapsedMilliseconds,
        OuterDiameterPixels = row.OuterDiameterPixels,
        InnerDiameterPixels = row.InnerDiameterPixels,
        NutCount = row.NutCount,
        InnerCircumferencePixels = row.InnerCircumferencePixels,
        InnerCircumferenceMillimeters = row.InnerCircumferenceMillimeters,
        ScratchCount = row.ScratchCount,
        Detail = row.Detail,
        ImagePath = row.ImagePath
    };

    private sealed class DbRecord
    {
        public long Id { get; set; }
        public string InspectionTime { get; set; } = string.Empty;
        public int ProductNumber { get; set; }
        public string Verdict { get; set; } = string.Empty;
        public int ErrorCode { get; set; }
        public double ElapsedMilliseconds { get; set; }
        public double? OuterDiameterPixels { get; set; }
        public double? InnerDiameterPixels { get; set; }
        public int NutCount { get; set; }
        public double? InnerCircumferencePixels { get; set; }
        public double? InnerCircumferenceMillimeters { get; set; }
        public int ScratchCount { get; set; }
        public string Detail { get; set; } = string.Empty;
        public string ImagePath { get; set; } = string.Empty;
    }

    private sealed class StatsRow
    {
        public long Total { get; set; }
        public long Ok { get; set; }
        public long Ng { get; set; }
        public long Error { get; set; }
    }

    private const string SchemaSql = """
    PRAGMA journal_mode=WAL;
    PRAGMA synchronous=NORMAL;
    CREATE TABLE IF NOT EXISTS InspectionRecords(
        Id INTEGER PRIMARY KEY AUTOINCREMENT,
        InspectionTime TEXT NOT NULL,
        ProductNumber INTEGER NOT NULL,
        Verdict TEXT NOT NULL,
        ErrorCode INTEGER NOT NULL,
        ElapsedMilliseconds REAL NOT NULL,
        OuterDiameterPixels REAL NULL,
        InnerDiameterPixels REAL NULL,
        NutCount INTEGER NOT NULL DEFAULT 0,
        InnerCircumferencePixels REAL NULL,
        InnerCircumferenceMillimeters REAL NULL,
        ScratchCount INTEGER NOT NULL,
        Detail TEXT NOT NULL,
        ImagePath TEXT NOT NULL
    );
    CREATE INDEX IF NOT EXISTS IX_InspectionRecords_Time ON InspectionRecords(InspectionTime DESC);
    CREATE INDEX IF NOT EXISTS IX_InspectionRecords_Product ON InspectionRecords(ProductNumber, InspectionTime DESC);
    CREATE INDEX IF NOT EXISTS IX_InspectionRecords_Verdict ON InspectionRecords(Verdict, InspectionTime DESC);
    """;
}
