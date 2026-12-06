-- V6: independent local party/contact identity and stable business identifiers.
-- Rebuild Parties only on a fresh database or an explicitly created upgrade copy.
ALTER TABLE Businesses ADD COLUMN PublicId TEXT
    CHECK(PublicId IS NULL OR (length(PublicId)=32 AND PublicId NOT GLOB '*[^0-9a-f]*'));
UPDATE Businesses SET PublicId=lower(hex(randomblob(16))) WHERE PublicId IS NULL;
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

CREATE TABLE Parties_v6 (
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
    CHECK(Role<>'Owner' OR OwnerUserId IS NOT NULL),
    UNIQUE(BusinessId,Id),
    UNIQUE(PublicId),
    UNIQUE(BusinessId,OwnerUserId),
    FOREIGN KEY(BusinessId,OwnerUserId) REFERENCES BusinessUsers(BusinessId,UserId)
) STRICT;
INSERT INTO Parties_v6(Id,BusinessId,Name,Phone,Address,Role,Active)
SELECT Id,BusinessId,Name,Phone,Address,Role,Active FROM Parties;
-- Never infer an owner's identity from a possibly shared phone or name.
INSERT INTO Parties_v6(BusinessId,Name,Role,OwnerUserId,Active)
SELECT m.BusinessId,u.DisplayName,'Owner',m.UserId,
    CASE WHEN m.Active=1 AND u.Active=1 THEN 1 ELSE 0 END
FROM BusinessUsers m JOIN Users u ON u.Id=m.UserId
WHERE m.Role='Owner' AND u.AccountType='Normal';
DROP TABLE Parties;
ALTER TABLE Parties_v6 RENAME TO Parties;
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
