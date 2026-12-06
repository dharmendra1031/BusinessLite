ALTER TABLE Businesses ADD COLUMN BillingEnabled INTEGER NOT NULL DEFAULT 1
    CHECK(BillingEnabled IN (0,1) AND (BillingEnabled=1 OR
        (SalesReturnEnabled=0 AND DiscountEnabled=0 AND SalesReportsEnabled=0)));
