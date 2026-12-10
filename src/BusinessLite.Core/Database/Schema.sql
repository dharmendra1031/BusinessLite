-- BusinessLite fresh installation schema. No migrations or legacy data imports.

-- Installation, identity, business and catalogue tables.
CREATE TABLE InstallationSettings (
    Id INTEGER PRIMARY KEY CHECK (Id = 1),
    InstallationId TEXT NOT NULL UNIQUE CHECK (length(InstallationId) = 36),
    CreatedUtc TEXT NOT NULL,
    SetupComplete INTEGER NOT NULL DEFAULT 0 CHECK (SetupComplete IN (0,1))
) STRICT;

CREATE TABLE Users (
    Id INTEGER PRIMARY KEY,
    UsernameKey TEXT NOT NULL UNIQUE CHECK (length(UsernameKey) BETWEEN 1 AND 128),
    DisplayName TEXT NOT NULL CHECK (length(trim(DisplayName)) BETWEEN 1 AND 200),
    PasswordHash TEXT NOT NULL CHECK (length(PasswordHash) > 0),
    AccountType TEXT NOT NULL CHECK (AccountType IN ('Developer','Normal')),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    SecurityRevision INTEGER NOT NULL DEFAULT 0 CHECK (SecurityRevision >= 0),
    FailedAttempts INTEGER NOT NULL DEFAULT 0 CHECK (FailedAttempts BETWEEN 0 AND 5),
    LockedUntilUtc TEXT
) STRICT;

CREATE TABLE Businesses (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL CHECK (length(trim(Name)) BETWEEN 1 AND 200),
    BusinessType TEXT NOT NULL,
    Currency TEXT NOT NULL CHECK (Currency GLOB '[A-Z][A-Z][A-Z]'),
    TimeZoneId TEXT NOT NULL,
    SettingsRevision INTEGER NOT NULL DEFAULT 0 CHECK (SettingsRevision >= 0),
    SetupComplete INTEGER NOT NULL DEFAULT 0 CHECK (SetupComplete IN (0,1)),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    PurchaseEnabled INTEGER NOT NULL DEFAULT 0 CHECK (PurchaseEnabled IN (0,1)),
    InventoryEnabled INTEGER NOT NULL DEFAULT 0 CHECK (InventoryEnabled IN (0,1)),
    SupplierEnabled INTEGER NOT NULL DEFAULT 0 CHECK (SupplierEnabled IN (0,1)),
    SupplierPayablesEnabled INTEGER NOT NULL DEFAULT 0 CHECK (SupplierPayablesEnabled IN (0,1)),
    CustomerEnabled INTEGER NOT NULL DEFAULT 0 CHECK (CustomerEnabled IN (0,1)),
    CustomerCreditEnabled INTEGER NOT NULL DEFAULT 0 CHECK (CustomerCreditEnabled IN (0,1)),
    SalesReturnEnabled INTEGER NOT NULL DEFAULT 0 CHECK (SalesReturnEnabled IN (0,1)),
    PurchaseReturnEnabled INTEGER NOT NULL DEFAULT 0 CHECK (PurchaseReturnEnabled IN (0,1)),
    CashRegisterEnabled INTEGER NOT NULL DEFAULT 0 CHECK (CashRegisterEnabled IN (0,1)),
    DiscountEnabled INTEGER NOT NULL DEFAULT 0 CHECK (DiscountEnabled IN (0,1)),
    SalesReportsEnabled INTEGER NOT NULL DEFAULT 0 CHECK (SalesReportsEnabled IN (0,1)),
    ProfitReportsEnabled INTEGER NOT NULL DEFAULT 0 CHECK (ProfitReportsEnabled IN (0,1)),
    MultiBranchEnabled INTEGER NOT NULL DEFAULT 0 CHECK (MultiBranchEnabled IN (0,1)),
    StockTransferEnabled INTEGER NOT NULL DEFAULT 0 CHECK (StockTransferEnabled IN (0,1)),
    BillingEnabled INTEGER NOT NULL DEFAULT 1
        CHECK(BillingEnabled IN (0,1) AND (BillingEnabled=1 OR
        (SalesReturnEnabled=0 AND DiscountEnabled=0 AND SalesReportsEnabled=0))),
    PublicId TEXT
        CHECK(PublicId IS NULL OR (length(PublicId)=32 AND PublicId NOT GLOB '*[^0-9a-f]*')),
    CHECK (CustomerCreditEnabled <= CustomerEnabled),
    CHECK (SupplierPayablesEnabled <= SupplierEnabled AND SupplierPayablesEnabled <= PurchaseEnabled),
    CHECK (PurchaseReturnEnabled <= PurchaseEnabled),
    CHECK (StockTransferEnabled <= InventoryEnabled AND StockTransferEnabled <= MultiBranchEnabled)
) STRICT;

CREATE TABLE Locations (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    Code TEXT NOT NULL CHECK (length(trim(Code)) BETWEEN 1 AND 40),
    Name TEXT NOT NULL CHECK (length(trim(Name)) BETWEEN 1 AND 200),
    IsDefault INTEGER NOT NULL DEFAULT 0 CHECK (IsDefault IN (0,1)),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    PrinterName TEXT,
    UNIQUE (BusinessId,Id),
    UNIQUE (BusinessId,Code)
) STRICT;
CREATE UNIQUE INDEX UX_Locations_Default ON Locations(BusinessId) WHERE IsDefault = 1;

CREATE TABLE BusinessUsers (
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    UserId INTEGER NOT NULL REFERENCES Users(Id),
    Role TEXT NOT NULL CHECK (Role IN ('Owner','Manager','Cashier')),
    AllLocations INTEGER NOT NULL DEFAULT 0 CHECK (AllLocations IN (0,1)),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    PRIMARY KEY (BusinessId,UserId)
) STRICT;

CREATE TABLE UserLocations (
    BusinessId INTEGER NOT NULL,
    UserId INTEGER NOT NULL,
    LocationId INTEGER NOT NULL,
    PRIMARY KEY (BusinessId,UserId,LocationId),
    FOREIGN KEY (BusinessId,UserId) REFERENCES BusinessUsers(BusinessId,UserId),
    FOREIGN KEY (BusinessId,LocationId) REFERENCES Locations(BusinessId,Id)
) STRICT;

CREATE TABLE AuditEvents (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER REFERENCES Businesses(Id),
    ActorUserId INTEGER REFERENCES Users(Id),
    Action TEXT NOT NULL CHECK (length(trim(Action)) > 0),
    Target TEXT NOT NULL,
    CreatedUtc TEXT NOT NULL,
    Summary TEXT NOT NULL
) STRICT;
CREATE INDEX IX_AuditEvents_Business_Time ON AuditEvents(BusinessId,CreatedUtc,Id);

-- Standard units only in this foundation; custom scoped units need a reviewed extension.
CREATE TABLE Units (
    Id INTEGER PRIMARY KEY,
    Code TEXT NOT NULL UNIQUE CHECK (length(trim(Code)) BETWEEN 1 AND 20),
    Name TEXT NOT NULL,
    Dimension TEXT NOT NULL CHECK (Dimension IN ('Count','Mass','Volume','Length','Package')),
    TicksPerUnit INTEGER NOT NULL CHECK (TicksPerUnit BETWEEN 1 AND 1000000),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1))
) STRICT;

CREATE TABLE Categories (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    Name TEXT NOT NULL CHECK (length(trim(Name)) BETWEEN 1 AND 200),
    NameKey TEXT NOT NULL CHECK (length(NameKey) > 0),
    ParentId INTEGER,
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    UNIQUE (BusinessId,Id),
    UNIQUE (BusinessId,NameKey),
    CHECK (ParentId IS NULL OR ParentId <> Id),
    FOREIGN KEY (BusinessId,ParentId) REFERENCES Categories(BusinessId,Id)
) STRICT;

CREATE TABLE Products (
    Id INTEGER PRIMARY KEY,
    Name TEXT NOT NULL CHECK (length(trim(Name)) BETWEEN 1 AND 300),
    Brand TEXT,
    VerifiedGtin TEXT UNIQUE CHECK (VerifiedGtin IS NULL OR
        (length(VerifiedGtin) = 14 AND VerifiedGtin NOT GLOB '*[^0-9]*')),
    BaseUnitId INTEGER NOT NULL REFERENCES Units(Id),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1))
) STRICT;

CREATE TABLE BusinessProducts (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    ProductId INTEGER NOT NULL REFERENCES Products(Id),
    CategoryId INTEGER,
    DisplayName TEXT NOT NULL CHECK (length(trim(DisplayName)) BETWEEN 1 AND 300),
    SearchKey TEXT NOT NULL CHECK (length(SearchKey) > 0),
    SkuKey TEXT CHECK (SkuKey IS NULL OR length(SkuKey) > 0),
    SellingPricePaise INTEGER CHECK (SellingPricePaise IS NULL OR SellingPricePaise BETWEEN 1 AND 100000000000),
    TrackStock INTEGER NOT NULL DEFAULT 0 CHECK (TrackStock IN (0,1)),
    Revision INTEGER NOT NULL DEFAULT 0 CHECK (Revision >= 0),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    UNIQUE (BusinessId,Id),
    UNIQUE (BusinessId,ProductId),
    UNIQUE (BusinessId,SkuKey),
    FOREIGN KEY (BusinessId,CategoryId) REFERENCES Categories(BusinessId,Id)
) STRICT;
CREATE INDEX IX_BusinessProducts_Search ON BusinessProducts(BusinessId,Active,SearchKey,Id);

CREATE TABLE ProductUnits (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    BusinessProductId INTEGER NOT NULL,
    UnitId INTEGER NOT NULL REFERENCES Units(Id),
    Numerator INTEGER NOT NULL CHECK (Numerator BETWEEN 1 AND 1000000000),
    Denominator INTEGER NOT NULL CHECK (Denominator BETWEEN 1 AND 1000000000),
    IsBase INTEGER NOT NULL DEFAULT 0 CHECK (IsBase IN (0,1)),
    SellingPricePaise INTEGER CHECK (SellingPricePaise IS NULL OR SellingPricePaise BETWEEN 1 AND 100000000000),
    Active INTEGER NOT NULL DEFAULT 1 CHECK (Active IN (0,1)),
    UNIQUE (BusinessId,BusinessProductId,Id),
    CHECK (IsBase = 0 OR (Numerator = 1 AND Denominator = 1 AND Active = 1)),
    FOREIGN KEY (BusinessId,BusinessProductId) REFERENCES BusinessProducts(BusinessId,Id)
) STRICT;

CREATE TABLE ProductCodes (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL,
    BusinessProductId INTEGER NOT NULL,
    ProductUnitId INTEGER,
    CodeKey TEXT NOT NULL CHECK (length(CodeKey) BETWEEN 1 AND 128),
    UNIQUE (BusinessId,CodeKey),
    FOREIGN KEY (BusinessId,BusinessProductId) REFERENCES BusinessProducts(BusinessId,Id),
    FOREIGN KEY (BusinessId,BusinessProductId,ProductUnitId)
        REFERENCES ProductUnits(BusinessId,BusinessProductId,Id)
) STRICT;

-- Transaction storage. Posting rules belong to the shared C# core.
CREATE TABLE Parties (
    Id INTEGER PRIMARY KEY,
    BusinessId INTEGER NOT NULL REFERENCES Businesses(Id),
    Name TEXT NOT NULL CHECK(length(trim(Name)) BETWEEN 1 AND 200),
    Phone TEXT,
    Address TEXT,
    Role TEXT NOT NULL CHECK(Role IN ('Customer','Supplier','Both','Owner')),
    Active INTEGER NOT NULL DEFAULT 1 CHECK(Active IN (0,1)),
    PublicId TEXT NOT NULL DEFAULT (lower(hex(randomblob(16))))
        CHECK(length(PublicId)=32 AND PublicId NOT GLOB '*[^0-9a-f]*'),
    OwnerUserId INTEGER,
    Email TEXT,
    Revision INTEGER NOT NULL DEFAULT 0 CHECK(Revision>=0),
    CreditLimitPaise INTEGER NOT NULL DEFAULT 0
        CHECK(CreditLimitPaise BETWEEN 0 AND 1000000000000),
    CHECK(Role<>'Owner' OR OwnerUserId IS NOT NULL),
    UNIQUE(BusinessId,Id),
    UNIQUE(PublicId),
    UNIQUE(BusinessId,OwnerUserId),
    FOREIGN KEY(BusinessId,OwnerUserId) REFERENCES BusinessUsers(BusinessId,UserId)
) STRICT;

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
    CreditDueDate TEXT
        CHECK(CreditDueDate IS NULL OR
        (Type='Sale' AND PartyId IS NOT NULL AND length(CreditDueDate)=10
        AND date(CreditDueDate,'+0 days') IS CreditDueDate AND CreditDueDate>=BusinessDate)),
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

CREATE UNIQUE INDEX UX_ProductUnits_Base ON ProductUnits(BusinessId,BusinessProductId) WHERE IsBase = 1;
CREATE UNIQUE INDEX UX_ProductUnits_ActiveFactor
    ON ProductUnits(BusinessId,BusinessProductId,UnitId,Numerator,Denominator) WHERE Active = 1;

-- Every configuration is an identity. Retire alternates instead of editing factors.
CREATE TRIGGER ProductUnits_Identity_Immutable
BEFORE UPDATE OF Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase ON ProductUnits
WHEN NEW.Id<>OLD.Id OR NEW.BusinessId<>OLD.BusinessId OR NEW.BusinessProductId<>OLD.BusinessProductId
    OR NEW.UnitId<>OLD.UnitId OR NEW.Numerator<>OLD.Numerator OR NEW.Denominator<>OLD.Denominator
    OR NEW.IsBase<>OLD.IsBase
BEGIN
    SELECT RAISE(ABORT,'Product unit identity and conversion are immutable');
END;

CREATE TRIGGER ProductUnits_NoDelete BEFORE DELETE ON ProductUnits
BEGIN
    SELECT RAISE(ABORT,'Retire alternate units instead of deleting them');
END;

CREATE TRIGGER ProductUnits_NoReactivate BEFORE UPDATE OF Active ON ProductUnits
WHEN OLD.Active=0 AND NEW.Active=1
BEGIN
    SELECT RAISE(ABORT,'Create a new unit version instead of reactivating an old version');
END;

CREATE TRIGGER ProductUnits_BaseIdentity_Insert BEFORE INSERT ON ProductUnits
WHEN EXISTS (
    SELECT 1 FROM BusinessProducts bp JOIN Products p ON p.Id=bp.ProductId
    WHERE bp.BusinessId=NEW.BusinessId AND bp.Id=NEW.BusinessProductId
      AND ((NEW.IsBase=1 AND NEW.UnitId<>p.BaseUnitId) OR
           (NEW.IsBase=0 AND NEW.UnitId=p.BaseUnitId))
)
BEGIN
    SELECT RAISE(ABORT,'Product unit does not match its base identity');
END;

CREATE TRIGGER Products_BaseUnit_Immutable BEFORE UPDATE OF BaseUnitId ON Products
WHEN NEW.BaseUnitId<>OLD.BaseUnitId
    AND EXISTS (SELECT 1 FROM BusinessProducts bp WHERE bp.ProductId=OLD.Id)
BEGIN
    SELECT RAISE(ABORT,'Base unit is immutable after a business listing exists');
END;

CREATE TRIGGER Units_Definition_Immutable BEFORE UPDATE OF Code,Dimension,TicksPerUnit,Active ON Units
WHEN (NEW.Code<>OLD.Code OR NEW.Dimension<>OLD.Dimension OR NEW.TicksPerUnit<>OLD.TicksPerUnit OR NEW.Active<>OLD.Active)
    AND (EXISTS (SELECT 1 FROM Products p WHERE p.BaseUnitId=OLD.Id)
         OR EXISTS (SELECT 1 FROM ProductUnits pu WHERE pu.UnitId=OLD.Id))
BEGIN
    SELECT RAISE(ABORT,'Referenced unit definition and precision are immutable');
END;

CREATE UNIQUE INDEX UX_Businesses_PublicId ON Businesses(PublicId);
CREATE TRIGGER Businesses_PublicId_Assign AFTER INSERT ON Businesses
WHEN NEW.PublicId IS NULL
BEGIN
    UPDATE Businesses SET PublicId=lower(hex(randomblob(16))) WHERE Id=NEW.Id;
END;
CREATE TRIGGER Businesses_PublicId_Immutable BEFORE UPDATE OF PublicId ON Businesses
WHEN OLD.PublicId IS NOT NULL AND NEW.PublicId IS NOT OLD.PublicId
BEGIN
    SELECT RAISE(ABORT,'Business public identity is immutable');
END;

CREATE INDEX IX_Parties_Name ON Parties(BusinessId,Active,Name);
CREATE INDEX IX_Parties_Phone ON Parties(BusinessId,Phone);

CREATE TRIGGER Parties_OwnerLink_Insert BEFORE INSERT ON Parties
WHEN NEW.OwnerUserId IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM BusinessUsers m JOIN Users u ON u.Id=m.UserId
    WHERE m.BusinessId=NEW.BusinessId AND m.UserId=NEW.OwnerUserId
        AND m.Role='Owner' AND m.Active=1 AND u.Active=1 AND u.AccountType='Normal')
BEGIN
    SELECT RAISE(ABORT,'Owner link requires active owner membership');
END;
CREATE TRIGGER Parties_Identity_Immutable BEFORE UPDATE OF Id,BusinessId,PublicId,OwnerUserId ON Parties
WHEN NEW.Id IS NOT OLD.Id OR NEW.BusinessId IS NOT OLD.BusinessId
    OR NEW.PublicId IS NOT OLD.PublicId OR NEW.OwnerUserId IS NOT OLD.OwnerUserId
BEGIN
    SELECT RAISE(ABORT,'Party identity and owner link are immutable');
END;
CREATE TRIGGER Parties_NoDelete BEFORE DELETE ON Parties
BEGIN
    SELECT RAISE(ABORT,'Deactivate a party rather than deleting identity');
END;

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
