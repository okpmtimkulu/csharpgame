CREATE TABLE dbo.StandingOrders
(
    Id            INT IDENTITY(1,1) NOT NULL,
    AccountId     INT               NOT NULL,
    BeneficiaryId INT               NOT NULL,
    Amount        DECIMAL(19,4)     NOT NULL,
    DayOfMonth    TINYINT           NOT NULL,
    NextRunOn     DATE              NOT NULL,
    IsActive      BIT               NOT NULL CONSTRAINT DF_StandingOrders_IsActive DEFAULT 1,

    CONSTRAINT PK_StandingOrders PRIMARY KEY CLUSTERED (Id),
    CONSTRAINT FK_StandingOrders_Accounts FOREIGN KEY (AccountId) REFERENCES dbo.Accounts (Id),
    CONSTRAINT FK_StandingOrders_Beneficiaries FOREIGN KEY (BeneficiaryId) REFERENCES dbo.Beneficiaries (Id),
    CONSTRAINT CK_StandingOrders_Amount CHECK (Amount > 0),
    CONSTRAINT CK_StandingOrders_DayOfMonth CHECK (DayOfMonth BETWEEN 1 AND 28)
);

-- The nightly job asks for active orders that are due.
CREATE INDEX IX_StandingOrders_NextRunOn ON dbo.StandingOrders (NextRunOn) INCLUDE (AccountId, Amount) WHERE IsActive = 1;
