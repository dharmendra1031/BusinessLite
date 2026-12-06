-- Rebuild only ProductUnits. Preserve existing IDs and all foreign-key targets.
-- The caller owns the transaction; nonempty upgrades must operate on a separate copy.
CREATE TABLE ProductUnits_v4 (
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

INSERT INTO ProductUnits_v4(Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase,SellingPricePaise,Active)
SELECT Id,BusinessId,BusinessProductId,UnitId,Numerator,Denominator,IsBase,SellingPricePaise,Active FROM ProductUnits;

DROP TABLE ProductUnits;
ALTER TABLE ProductUnits_v4 RENAME TO ProductUnits;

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
