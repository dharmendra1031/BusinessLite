-- Version 2: transaction storage. Posting rules belong to the shared C# core.
CREATE TABLE Parties (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 200),
    Phone TEXT,
    Address TEXT,
    Role TEXT NOT NULL CHECK(Role IN ('Customer','Supplier','Both')),
    Active INTEGER NOT NULL DEFAULT 1 CHECK(Active IN (0,1)),
    UNIQUE(BusinessId,Id)
) STRICT;
CREATE INDEX IX_Parties_Name ON Parties(BusinessId,Active,Name);
CREATE INDEX IX_Parties_Phone ON Parties(BusinessId,Phone);

CREATE TABLE ReceiptProfiles (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    Version INTEGER NOT NULL CHECK(Version>0),
    MerchantName TEXT NOT NULL CHECK(length(trim(MerchantName))>0),
    Address TEXT,
    Phone TEXT,
    Logo BLOB,
    Layout TEXT NOT NULL CHECK(Layout IN ('A4','Thermal80')),
    UNIQUE(BusinessId,Id),
    UNIQUE(BusinessId,Version)
) STRICT;

CREATE TABLE Documents (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    Type TEXT NOT NULL CHECK(Type IN ('Sale','PurchaseInvoice','PurchaseOrder','GoodsReceipt','SaleReturn','PurchaseReturn','StockOpening','StockAdjustment','TransferDispatch','TransferReceipt')),
    State TEXT NOT NULL CHECK(State IN ('Draft','Posted','Cancelled')),
    Series TEXT NOT NULL CHECK(length(trim(Series))>0),
    Number INTEGER CHECK(Number>0),
    PartyId INTEGER,
    Currency TEXT NOT NULL CHECK(Currency GLOB '[A-Z][A-Z][A-Z]'),
    BusinessDate TEXT NOT NULL,
    CreatedUtc TEXT NOT NULL,
    PostedUtc TEXT,
    ActorUserId INTEGER NOT NULL,
    RequestKey TEXT,
    RequestHash TEXT,
    SubtotalPaise INTEGER NOT NULL CHECK(SubtotalPaise BETWEEN 0 AND 1000000000000),
    DiscountPaise INTEGER NOT NULL CHECK(DiscountPaise BETWEEN 0 AND SubtotalPaise),
    TotalPaise INTEGER NOT NULL CHECK(TotalPaise=SubtotalPaise-DiscountPaise),
    ReceiptProfileId INTEGER,
    PartyNameSnapshot TEXT,
    InventoryTracked INTEGER NOT NULL DEFAULT 0 CHECK(InventoryTracked IN (0,1)),
    SupplierInvoiceReference TEXT,
    CHECK((RequestKey IS NULL AND RequestHash IS NULL) OR
          (RequestKey IS NOT NULL AND length(RequestKey)>0 AND RequestHash IS NOT NULL AND length(RequestHash)=64)),
    CHECK((State='Posted' AND Number IS NOT NULL AND PostedUtc IS NOT NULL AND RequestKey IS NOT NULL)
       OR (State<>'Posted' AND Number IS NULL AND PostedUtc IS NULL)),
    CHECK(Type<>'Sale' OR State<>'Posted' OR ReceiptProfileId IS NOT NULL),
    UNIQUE(BusinessId,Id),
    UNIQUE(BusinessId,Id,LocationId),
    UNIQUE(BusinessId,Id,Currency),
    UNIQUE(BusinessId,Type,Series,Number),
    UNIQUE(BusinessId,RequestKey),
    FOREIGN KEY(BusinessId,LocationId) REFERENCES Locations(BusinessId,Id),
    FOREIGN KEY(BusinessId,PartyId) REFERENCES Parties(BusinessId,Id),
    FOREIGN KEY(BusinessId,ActorUserId) REFERENCES BusinessUsers(BusinessId,UserId),
    FOREIGN KEY(BusinessId,ReceiptProfileId) REFERENCES ReceiptProfiles(BusinessId,Id)
) STRICT;
CREATE INDEX IX_Documents_Date ON Documents(BusinessId,LocationId,Type,BusinessDate,Id);
CREATE INDEX IX_Documents_Party ON Documents(BusinessId,PartyId,BusinessDate,Id);

CREATE TABLE DocumentLines (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    DocumentId INTEGER NOT NULL,
    LineNo INTEGER NOT NULL CHECK(LineNo>0),
    BusinessProductId INTEGER NOT NULL,
    ProductUnitId INTEGER NOT NULL,
    ProductNameSnapshot TEXT NOT NULL,
    UnitCodeSnapshot TEXT NOT NULL,
    QuantityTicks INTEGER NOT NULL CHECK(QuantityTicks BETWEEN 1 AND 1000000000000),
    BaseQuantityTicks INTEGER NOT NULL CHECK(BaseQuantityTicks BETWEEN 1 AND 1000000000000),
    ConversionNumerator INTEGER NOT NULL CHECK(ConversionNumerator BETWEEN 1 AND 1000000000),
    ConversionDenominator INTEGER NOT NULL CHECK(ConversionDenominator BETWEEN 1 AND 1000000000),
    RatePaise INTEGER NOT NULL CHECK(RatePaise BETWEEN 0 AND 100000000000),
    GrossPaise INTEGER NOT NULL CHECK(GrossPaise BETWEEN 0 AND 1000000000000),
    DiscountPaise INTEGER NOT NULL CHECK(DiscountPaise BETWEEN 0 AND GrossPaise),
    NetPaise INTEGER NOT NULL CHECK(NetPaise=GrossPaise-DiscountPaise),
    CostPaise INTEGER CHECK(CostPaise BETWEEN 0 AND 1000000000000),
    StockApplicable INTEGER NOT NULL CHECK(StockApplicable IN (0,1)),
    UNIQUE(BusinessId,Id),
    UNIQUE(BusinessId,Id,BusinessProductId),
    UNIQUE(BusinessId,DocumentId,LineNo),
    FOREIGN KEY(BusinessId,DocumentId) REFERENCES Documents(BusinessId,Id),
    FOREIGN KEY(BusinessId,BusinessProductId,ProductUnitId) REFERENCES ProductUnits(BusinessId,BusinessProductId,Id)
) STRICT;

CREATE TABLE DocumentLinks (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    FromDocumentId INTEGER NOT NULL,
    ToDocumentId INTEGER NOT NULL,
    Kind TEXT NOT NULL CHECK(Kind IN ('ReceiptAgainstOrder','InvoiceAgainstReceipt','ReturnAgainstInvoice','CreditOffset','Exchange','TransferReceipt','Reversal')),
    AppliedPaise INTEGER CHECK(AppliedPaise BETWEEN 1 AND 1000000000000),
    CHECK(FromDocumentId<>ToDocumentId),
    CHECK((Kind='CreditOffset' AND AppliedPaise IS NOT NULL) OR (Kind<>'CreditOffset' AND AppliedPaise IS NULL)),
    UNIQUE(BusinessId,FromDocumentId,ToDocumentId,Kind),
    FOREIGN KEY(BusinessId,FromDocumentId) REFERENCES Documents(BusinessId,Id),
    FOREIGN KEY(BusinessId,ToDocumentId) REFERENCES Documents(BusinessId,Id)
) STRICT;
CREATE INDEX IX_DocumentLinks_To ON DocumentLinks(BusinessId,ToDocumentId,Kind);

CREATE TABLE DocumentLineLinks (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    FromLineId INTEGER NOT NULL,
    ToLineId INTEGER NOT NULL,
    Kind TEXT NOT NULL CHECK(Kind IN ('ReceiptAgainstOrder','InvoiceAgainstReceipt','ReturnAgainstInvoice','TransferReceipt','Reversal')),
    AppliedBaseTicks INTEGER NOT NULL CHECK(AppliedBaseTicks BETWEEN 1 AND 1000000000000),
    AppliedPaise INTEGER CHECK(AppliedPaise BETWEEN 0 AND 1000000000000),
    CHECK(FromLineId<>ToLineId),
    UNIQUE(BusinessId,FromLineId,ToLineId,Kind),
    FOREIGN KEY(BusinessId,FromLineId) REFERENCES DocumentLines(BusinessId,Id),
    FOREIGN KEY(BusinessId,ToLineId) REFERENCES DocumentLines(BusinessId,Id)
) STRICT;
CREATE INDEX IX_DocumentLineLinks_To ON DocumentLineLinks(BusinessId,ToLineId,Kind);

CREATE TABLE Payments (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    PartyId INTEGER,
    Direction TEXT NOT NULL CHECK(Direction IN ('IN','OUT')),
    Method TEXT NOT NULL CHECK(Method IN ('Cash','UPI')),
    Purpose TEXT NOT NULL CHECK(Purpose IN ('Sale','Collection','Purchase','SupplierPayment','SaleRefund','PurchaseRefund')),
    AmountPaise INTEGER NOT NULL CHECK(AmountPaise BETWEEN 1 AND 1000000000000),
    Currency TEXT NOT NULL CHECK(Currency GLOB '[A-Z][A-Z][A-Z]'),
    CreatedUtc TEXT NOT NULL,
    ActorUserId INTEGER NOT NULL,
    RequestKey TEXT NOT NULL CHECK(length(RequestKey)>0),
    RequestHash TEXT NOT NULL CHECK(length(RequestHash)=64),
    TenderPaise INTEGER,
    ChangePaise INTEGER,
    CHECK((Direction='IN' AND Purpose IN ('Sale','Collection','PurchaseRefund')) OR
          (Direction='OUT' AND Purpose IN ('Purchase','SupplierPayment','SaleRefund'))),
    CHECK((TenderPaise IS NULL AND ChangePaise IS NULL) OR
          (Method='Cash' AND Direction='IN' AND TenderPaise IS NOT NULL AND ChangePaise IS NOT NULL
          AND TenderPaise BETWEEN AmountPaise AND 1000000000000 AND ChangePaise=TenderPaise-AmountPaise)),
    UNIQUE(BusinessId,Id),
    UNIQUE(BusinessId,Id,Currency),
    UNIQUE(BusinessId,Id,LocationId,Method),
    UNIQUE(BusinessId,RequestKey),
    FOREIGN KEY(BusinessId,LocationId) REFERENCES Locations(BusinessId,Id),
    FOREIGN KEY(BusinessId,PartyId) REFERENCES Parties(BusinessId,Id),
    FOREIGN KEY(BusinessId,ActorUserId) REFERENCES BusinessUsers(BusinessId,UserId)
) STRICT;
CREATE INDEX IX_Payments_Party ON Payments(BusinessId,PartyId,CreatedUtc,Id);

CREATE TABLE PaymentAllocations (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    PaymentId INTEGER NOT NULL,
    DocumentId INTEGER NOT NULL,
    Currency TEXT NOT NULL,
    AppliedPaise INTEGER NOT NULL CHECK(AppliedPaise BETWEEN 1 AND 1000000000000),
    UNIQUE(BusinessId,PaymentId,DocumentId),
    FOREIGN KEY(BusinessId,PaymentId,Currency) REFERENCES Payments(BusinessId,Id,Currency),
    FOREIGN KEY(BusinessId,DocumentId,Currency) REFERENCES Documents(BusinessId,Id,Currency)
) STRICT;
CREATE INDEX IX_PaymentAllocations_Document ON PaymentAllocations(BusinessId,DocumentId);

CREATE TABLE StockBalances (
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    BusinessProductId INTEGER NOT NULL,
    Epoch INTEGER NOT NULL CHECK(Epoch>0),
    BaseTicks INTEGER NOT NULL CHECK(BaseTicks BETWEEN 0 AND 1000000000000),
    ValuePaise INTEGER CHECK(ValuePaise BETWEEN 0 AND 1000000000000),
    Revision INTEGER NOT NULL DEFAULT 0 CHECK(Revision>=0),
    CHECK(BaseTicks<>0 OR ValuePaise IS NULL OR ValuePaise=0),
    PRIMARY KEY(BusinessId,LocationId,BusinessProductId,Epoch),
    FOREIGN KEY(BusinessId,LocationId) REFERENCES Locations(BusinessId,Id),
    FOREIGN KEY(BusinessId,BusinessProductId) REFERENCES BusinessProducts(BusinessId,Id)
) STRICT;

CREATE TABLE StockMovements (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    BusinessProductId INTEGER NOT NULL,
    SourceLineId INTEGER NOT NULL,
    Leg TEXT NOT NULL CHECK(Leg IN ('Sale','Purchase','Return','Opening','Adjustment','Dispatch','Receipt','Damage','Loss','Returned')),
    Epoch INTEGER NOT NULL,
    DeltaBaseTicks INTEGER NOT NULL CHECK(DeltaBaseTicks BETWEEN -1000000000000 AND 1000000000000 AND DeltaBaseTicks<>0),
    DeltaValuePaise INTEGER CHECK(DeltaValuePaise BETWEEN -1000000000000 AND 1000000000000),
    ResultBaseTicks INTEGER NOT NULL CHECK(ResultBaseTicks BETWEEN 0 AND 1000000000000),
    CreatedUtc TEXT NOT NULL,
    ActorUserId INTEGER NOT NULL,
    UNIQUE(BusinessId,SourceLineId,Leg),
    FOREIGN KEY(BusinessId,LocationId,BusinessProductId,Epoch) REFERENCES StockBalances(BusinessId,LocationId,BusinessProductId,Epoch),
    FOREIGN KEY(BusinessId,SourceLineId,BusinessProductId) REFERENCES DocumentLines(BusinessId,Id,BusinessProductId),
    FOREIGN KEY(BusinessId,ActorUserId) REFERENCES BusinessUsers(BusinessId,UserId)
) STRICT;
CREATE INDEX IX_StockMovements_Product ON StockMovements(BusinessId,LocationId,BusinessProductId,CreatedUtc,Id);

CREATE TABLE CashRegisterSessions (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    RegisterCode TEXT NOT NULL CHECK(length(trim(RegisterCode))>0),
    State TEXT NOT NULL CHECK(State IN ('Open','Closed')),
    OpenedUtc TEXT NOT NULL,
    OpenedBy INTEGER NOT NULL,
    OpeningPaise INTEGER NOT NULL CHECK(OpeningPaise BETWEEN 0 AND 1000000000000),
    ClosedUtc TEXT,
    ClosedBy INTEGER,
    ExpectedPaise INTEGER,
    PhysicalPaise INTEGER,
    CHECK((State='Open' AND ClosedUtc IS NULL AND ClosedBy IS NULL AND ExpectedPaise IS NULL AND PhysicalPaise IS NULL)
       OR (State='Closed' AND ClosedUtc IS NOT NULL AND ClosedBy IS NOT NULL AND ExpectedPaise IS NOT NULL
           AND PhysicalPaise IS NOT NULL AND PhysicalPaise BETWEEN 0 AND 1000000000000)),
    UNIQUE(BusinessId,Id,LocationId),
    FOREIGN KEY(BusinessId,LocationId) REFERENCES Locations(BusinessId,Id),
    FOREIGN KEY(BusinessId,OpenedBy) REFERENCES BusinessUsers(BusinessId,UserId),
    FOREIGN KEY(BusinessId,ClosedBy) REFERENCES BusinessUsers(BusinessId,UserId)
) STRICT;
CREATE UNIQUE INDEX UX_CashRegister_Open ON CashRegisterSessions(BusinessId,LocationId,RegisterCode) WHERE State='Open';

CREATE TABLE CashRegisterMovements (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    SessionId INTEGER NOT NULL,
    PaymentId INTEGER,
    PaymentMethod TEXT NOT NULL DEFAULT 'Cash' CHECK(PaymentMethod='Cash'),
    DeltaPaise INTEGER NOT NULL CHECK(DeltaPaise BETWEEN -1000000000000 AND 1000000000000 AND DeltaPaise<>0),
    Kind TEXT NOT NULL CHECK(Kind IN ('Payment','CashIn','CashOut')),
    Reason TEXT,
    CreatedUtc TEXT NOT NULL,
    ActorUserId INTEGER NOT NULL,
    RequestKey TEXT NOT NULL CHECK(length(RequestKey)>0),
    CHECK((Kind='Payment' AND PaymentId IS NOT NULL) OR
          (Kind<>'Payment' AND PaymentId IS NULL AND Reason IS NOT NULL AND length(trim(Reason))>0)),
    CHECK(Kind<>'CashIn' OR DeltaPaise>0),
    CHECK(Kind<>'CashOut' OR DeltaPaise<0),
    UNIQUE(BusinessId,PaymentId),
    UNIQUE(BusinessId,RequestKey),
    FOREIGN KEY(BusinessId,SessionId,LocationId) REFERENCES CashRegisterSessions(BusinessId,Id,LocationId),
    FOREIGN KEY(BusinessId,PaymentId,LocationId,PaymentMethod) REFERENCES Payments(BusinessId,Id,LocationId,Method),
    FOREIGN KEY(BusinessId,ActorUserId) REFERENCES BusinessUsers(BusinessId,UserId)
) STRICT;
CREATE INDEX IX_CashRegisterMovements_Session ON CashRegisterMovements(BusinessId,SessionId,Id);

-- Series is business-wide; a location may use its own distinct series.
CREATE TABLE NumberSequences (
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    Type TEXT NOT NULL CHECK(Type IN ('Sale','PurchaseInvoice','PurchaseOrder','GoodsReceipt','SaleReturn','PurchaseReturn','StockOpening','StockAdjustment','TransferDispatch','TransferReceipt')),
    Series TEXT NOT NULL CHECK(length(trim(Series))>0),
    NextNumber INTEGER NOT NULL CHECK(NextNumber BETWEEN 1 AND 1000000000000),
    PRIMARY KEY(BusinessId,Type,Series)
) STRICT;

-- Posted document snapshots cannot be rewritten; add lines only while draft.
CREATE TRIGGER Documents_Posted_Update BEFORE UPDATE ON Documents WHEN OLD.State='Posted'
BEGIN SELECT RAISE(ABORT,'Posted document is immutable'); END;
CREATE TRIGGER Documents_Posted_Delete BEFORE DELETE ON Documents WHEN OLD.State='Posted'
BEGIN SELECT RAISE(ABORT,'Posted document is immutable'); END;
CREATE TRIGGER Lines_Posted_Insert BEFORE INSERT ON DocumentLines
WHEN EXISTS(SELECT 1 FROM Documents WHERE BusinessId=NEW.BusinessId AND Id=NEW.DocumentId AND State='Posted')
BEGIN SELECT RAISE(ABORT,'Posted lines are immutable'); END;
CREATE TRIGGER Lines_Posted_Update BEFORE UPDATE ON DocumentLines
WHEN EXISTS(SELECT 1 FROM Documents WHERE BusinessId=OLD.BusinessId AND Id=OLD.DocumentId AND State='Posted')
OR EXISTS(SELECT 1 FROM Documents WHERE BusinessId=NEW.BusinessId AND Id=NEW.DocumentId AND State='Posted')
BEGIN SELECT RAISE(ABORT,'Posted lines are immutable'); END;
CREATE TRIGGER Lines_Posted_Delete BEFORE DELETE ON DocumentLines
WHEN EXISTS(SELECT 1 FROM Documents WHERE BusinessId=OLD.BusinessId AND Id=OLD.DocumentId AND State='Posted')
BEGIN SELECT RAISE(ABORT,'Posted lines are immutable'); END;
CREATE TRIGGER Profiles_Used_Update BEFORE UPDATE ON ReceiptProfiles
WHEN EXISTS(SELECT 1 FROM Documents WHERE BusinessId=OLD.BusinessId AND ReceiptProfileId=OLD.Id AND State='Posted')
BEGIN SELECT RAISE(ABORT,'Used receipt profile is immutable'); END;
CREATE TRIGGER Payments_NoUpdate BEFORE UPDATE ON Payments
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER Payments_NoDelete BEFORE DELETE ON Payments
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER PaymentAllocations_NoUpdate BEFORE UPDATE ON PaymentAllocations
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER PaymentAllocations_NoDelete BEFORE DELETE ON PaymentAllocations
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER DocumentLinks_NoUpdate BEFORE UPDATE ON DocumentLinks
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER DocumentLinks_NoDelete BEFORE DELETE ON DocumentLinks
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER DocumentLineLinks_NoUpdate BEFORE UPDATE ON DocumentLineLinks
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER DocumentLineLinks_NoDelete BEFORE DELETE ON DocumentLineLinks
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER StockMovements_NoUpdate BEFORE UPDATE ON StockMovements
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER StockMovements_NoDelete BEFORE DELETE ON StockMovements
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER CashRegisterMovements_NoUpdate BEFORE UPDATE ON CashRegisterMovements
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
CREATE TRIGGER CashRegisterMovements_NoDelete BEFORE DELETE ON CashRegisterMovements
BEGIN SELECT RAISE(ABORT,'Append-only record'); END;
