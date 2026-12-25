-- One index. Choose the columns, and their order, with care.
CREATE INDEX IX_Transactions_PostedAt
ON dbo.Transactions (PostedAt);
