PRAGMA journal_mode=WAL;
PRAGMA synchronous=NORMAL;
PRAGMA busy_timeout=5000;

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

CREATE INDEX IF NOT EXISTS IX_InspectionRecords_Time
    ON InspectionRecords(InspectionTime DESC);
CREATE INDEX IF NOT EXISTS IX_InspectionRecords_Product
    ON InspectionRecords(ProductNumber, InspectionTime DESC);
CREATE INDEX IF NOT EXISTS IX_InspectionRecords_Verdict
    ON InspectionRecords(Verdict, InspectionTime DESC);
