-- Real standalone customer debts, not product invoices. Settlement rows link to
-- the existing Payments table; no duplicated payment amount or stored balance.
CREATE TABLE KhataEntries (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    PartyId INTEGER NOT NULL,
    DebtId INTEGER,
    PaymentId INTEGER,
    AmountPaise INTEGER CHECK(AmountPaise BETWEEN 1 AND 1000000000000),
    Currency TEXT NOT NULL CHECK(Currency GLOB '[A-Z][A-Z][A-Z]'),
    BusinessDate TEXT NOT NULL,
    DueDate TEXT CHECK(DueDate IS NULL OR (length(DueDate)=10 AND date(DueDate,'+0 days') IS DueDate)),
    Memo TEXT NOT NULL CHECK(length(trim(Memo)) BETWEEN 1 AND 200),
    CreatedUtc TEXT NOT NULL,
    ActorUserId INTEGER NOT NULL,
    RequestKey TEXT NOT NULL CHECK(length(RequestKey)=32),
    RequestHash TEXT NOT NULL CHECK(length(RequestHash)=64),
    CHECK((DebtId IS NULL AND PaymentId IS NULL AND AmountPaise IS NOT NULL)
        OR (DebtId IS NOT NULL AND PaymentId IS NOT NULL AND AmountPaise IS NULL AND DueDate IS NULL)),
    UNIQUE(BusinessId,Id,LocationId,PartyId,Currency),
    UNIQUE(BusinessId,RequestKey),
    UNIQUE(BusinessId,PaymentId),
    FOREIGN KEY(BusinessId,LocationId) REFERENCES Locations(BusinessId,Id),
    FOREIGN KEY(BusinessId,PartyId) REFERENCES Parties(BusinessId,Id),
    FOREIGN KEY(BusinessId,ActorUserId) REFERENCES BusinessUsers(BusinessId,UserId),
    FOREIGN KEY(BusinessId,DebtId,LocationId,PartyId,Currency)
        REFERENCES KhataEntries(BusinessId,Id,LocationId,PartyId,Currency),
    FOREIGN KEY(BusinessId,PaymentId,Currency) REFERENCES Payments(BusinessId,Id,Currency)
) STRICT;
CREATE INDEX IX_Khata_Party ON KhataEntries(BusinessId,PartyId,LocationId,Id);
CREATE INDEX IX_Khata_Debt ON KhataEntries(BusinessId,DebtId);
CREATE TRIGGER Khata_NoUpdate BEFORE UPDATE ON KhataEntries
BEGIN SELECT RAISE(ABORT,'Khata entry is immutable'); END;
CREATE TRIGGER Khata_NoDelete BEFORE DELETE ON KhataEntries
BEGIN SELECT RAISE(ABORT,'Khata entry is immutable'); END;
CREATE TRIGGER Khata_SettlementGuard BEFORE INSERT ON KhataEntries WHEN NEW.DebtId IS NOT NULL
BEGIN
    SELECT CASE WHEN NOT EXISTS (
        SELECT 1 FROM KhataEntries d WHERE d.BusinessId=NEW.BusinessId AND d.Id=NEW.DebtId
            AND d.LocationId=NEW.LocationId AND d.PartyId=NEW.PartyId AND d.Currency=NEW.Currency
            AND d.DebtId IS NULL
    ) OR NOT EXISTS (
        SELECT 1 FROM Payments p WHERE p.BusinessId=NEW.BusinessId AND p.Id=NEW.PaymentId
            AND p.LocationId=NEW.LocationId AND p.PartyId=NEW.PartyId AND p.Currency=NEW.Currency
            AND p.Direction='IN' AND p.Purpose='Collection'
            AND p.RequestKey=NEW.RequestKey||':khata' AND p.RequestHash=NEW.RequestHash
            AND NOT EXISTS(SELECT 1 FROM PaymentAllocations a WHERE a.BusinessId=p.BusinessId AND a.PaymentId=p.Id)
    ) THEN RAISE(ABORT,'Invalid khata settlement') END;
    SELECT CASE WHEN (
        SELECT COALESCE(SUM(p.AmountPaise),0) FROM KhataEntries k JOIN Payments p
            ON p.BusinessId=k.BusinessId AND p.Id=k.PaymentId
        WHERE k.BusinessId=NEW.BusinessId AND k.DebtId=NEW.DebtId
    ) + (SELECT AmountPaise FROM Payments WHERE BusinessId=NEW.BusinessId AND Id=NEW.PaymentId)
        > (SELECT AmountPaise FROM KhataEntries WHERE BusinessId=NEW.BusinessId AND Id=NEW.DebtId)
    THEN RAISE(ABORT,'Khata overpayment') END;
END;
CREATE TRIGGER Khata_NoInvoiceAllocation BEFORE INSERT ON PaymentAllocations
WHEN EXISTS(SELECT 1 FROM KhataEntries k WHERE k.BusinessId=NEW.BusinessId AND k.PaymentId=NEW.PaymentId)
BEGIN SELECT RAISE(ABORT,'Payment already belongs to khata'); END;
