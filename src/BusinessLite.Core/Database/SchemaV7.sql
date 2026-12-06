-- Additive credit policy; existing contacts have zero authorized credit.
ALTER TABLE Parties ADD COLUMN CreditLimitPaise INTEGER NOT NULL DEFAULT 0
    CHECK(CreditLimitPaise BETWEEN 0 AND 1000000000000);
ALTER TABLE Documents ADD COLUMN CreditDueDate TEXT
    CHECK(CreditDueDate IS NULL OR
        (Type='Sale' AND PartyId IS NOT NULL AND length(CreditDueDate)=10
        AND date(CreditDueDate,'+0 days') IS CreditDueDate AND CreditDueDate>=BusinessDate));
