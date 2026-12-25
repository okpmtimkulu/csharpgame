-- Parameters: @AccountId INT, @From DATETIME2, @To DATETIME2
SELECT
    PostedAt,
    Description,
    CASE WHEN Amount > 0 THEN Amount END AS MoneyIn,
    CASE WHEN Amount < 0 THEN -Amount END AS MoneyOut,
    SUM(Amount) OVER (ORDER BY PostedAt, Id ROWS UNBOUNDED PRECEDING) AS RunningTotal
FROM dbo.Transactions
WHERE AccountId = @AccountId
  AND PostedAt >= @From
  AND PostedAt < @To
ORDER BY PostedAt, Id;
