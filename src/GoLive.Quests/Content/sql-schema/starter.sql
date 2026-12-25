CREATE TABLE dbo.StandingOrders
(
    Id INT,
    AccountId INT,
    BeneficiaryId INT,
    Amount FLOAT,
    DayOfMonth INT,
    NextRunOn VARCHAR(20),
    IsActive BIT
);
