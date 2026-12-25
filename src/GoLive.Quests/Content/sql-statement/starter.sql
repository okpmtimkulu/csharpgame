-- Parameters: @AccountId INT, @From DATETIME2, @To DATETIME2
SELECT
    PostedAt,
    Description
FROM dbo.Transactions
WHERE AccountId = @AccountId;
