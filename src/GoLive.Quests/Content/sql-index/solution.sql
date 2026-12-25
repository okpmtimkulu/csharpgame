-- Seek on the account, already sorted by date, with the other columns along for the ride.
CREATE INDEX IX_Transactions_Account_PostedAt
ON dbo.Transactions (AccountId, PostedAt DESC)
INCLUDE (Description, Amount)
WITH (ONLINE = ON);
