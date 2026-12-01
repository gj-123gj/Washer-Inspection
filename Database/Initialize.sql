IF DB_ID(N'WasherInspectionCodex') IS NULL CREATE DATABASE WasherInspectionCodex;
GO
USE WasherInspectionCodex;
GO
IF OBJECT_ID(N'dbo.InspectionRecords', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InspectionRecords(
        Id BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_InspectionRecords PRIMARY KEY,
        InspectionTime DATETIMEOFFSET(3) NOT NULL,
        ProductNumber INT NOT NULL,
        Verdict NVARCHAR(10) NOT NULL,
        ErrorCode INT NOT NULL,
        ElapsedMilliseconds FLOAT NOT NULL,
        OuterDiameterPixels FLOAT NULL,
        InnerDiameterPixels FLOAT NULL,
        NutCount INT NOT NULL CONSTRAINT DF_InspectionRecords_NutCount DEFAULT 0,
        InnerCircumferencePixels FLOAT NULL,
        InnerCircumferenceMillimeters FLOAT NULL,
        ScratchCount INT NOT NULL,
        Detail NVARCHAR(1000) NOT NULL,
        ImagePath NVARCHAR(1024) NOT NULL
    );
    CREATE INDEX IX_InspectionRecords_Time ON dbo.InspectionRecords(InspectionTime DESC);
    CREATE INDEX IX_InspectionRecords_Product ON dbo.InspectionRecords(ProductNumber, InspectionTime DESC);
    CREATE INDEX IX_InspectionRecords_Verdict ON dbo.InspectionRecords(Verdict, InspectionTime DESC);
END
GO
IF COL_LENGTH(N'dbo.InspectionRecords', N'NutCount') IS NULL
    ALTER TABLE dbo.InspectionRecords ADD NutCount INT NOT NULL CONSTRAINT DF_InspectionRecords_NutCount_Migration DEFAULT 0;
IF COL_LENGTH(N'dbo.InspectionRecords', N'InnerCircumferencePixels') IS NULL
    ALTER TABLE dbo.InspectionRecords ADD InnerCircumferencePixels FLOAT NULL;
IF COL_LENGTH(N'dbo.InspectionRecords', N'InnerCircumferenceMillimeters') IS NULL
    ALTER TABLE dbo.InspectionRecords ADD InnerCircumferenceMillimeters FLOAT NULL;
GO
