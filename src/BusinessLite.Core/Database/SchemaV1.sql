-- Foundation only. Transaction tables will be added by later versioned migrations.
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
    UNIQUE (BusinessId,BusinessProductId,UnitId),
    CHECK (IsBase = 0 OR (Numerator = 1 AND Denominator = 1)),
    FOREIGN KEY (BusinessId,BusinessProductId) REFERENCES BusinessProducts(BusinessId,Id)
) STRICT;
CREATE UNIQUE INDEX UX_ProductUnits_Base ON ProductUnits(BusinessId,BusinessProductId) WHERE IsBase = 1;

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
