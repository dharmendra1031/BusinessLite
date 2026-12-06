using BusinessLite.Core.Setup;

internal static class SetupValidationTests
{
    internal static void Run()
    {
        Expect(SetupValidation.ValidateDeveloper(true, "", 12, "Developer"), SetupField.DeveloperUsername);
        Expect(SetupValidation.ValidateDeveloper(true, "dev", 0, "Developer"), SetupField.DeveloperPassword);
        Expect(SetupValidation.ValidateDeveloper(true, "dev", 11, "Developer"), SetupField.DeveloperPassword);
        Expect(SetupValidation.ValidateDeveloper(true, "dev", 12, ""), SetupField.DeveloperName);
        Expect(SetupValidation.ValidateDeveloper(false, "dev", 1, ""), SetupField.None);
        Expect(SetupValidation.ValidateDeveloper(true, "dev", 12, "Developer"), SetupField.None);

        Expect(SetupValidation.ValidateBusiness("", "Retail", ShopProfile.BillingOnly, "owner", "Owner", false, 12, 12), SetupField.BusinessName);
        Expect(SetupValidation.ValidateBusiness("Shop", "", ShopProfile.BillingOnly, "owner", "Owner", false, 12, 12), SetupField.BusinessType);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", null, "owner", "Owner", false, 12, 12), SetupField.BusinessProfile);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", (ShopProfile)999, "owner", "Owner", false, 12, 12), SetupField.BusinessProfile);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "", "Owner", false, 12, 12), SetupField.OwnerUsername);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "owner", "", false, 12, 12), SetupField.OwnerName);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "owner", "", true, 0, 12), SetupField.OwnerPassword);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "owner", "Owner", false, 11, 12), SetupField.OwnerPassword);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "owner", "", true, 1, 0), SetupField.DeveloperPassword);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "owner", "", true, 1, 12), SetupField.None);
        Expect(SetupValidation.ValidateBusiness("Shop", "Retail", ShopProfile.BillingOnly, "owner", "Owner", false, 12, 12), SetupField.None);
        Console.WriteLine("PASS shared setup validation");
    }

    private static void Expect(SetupValidationResult result, SetupField expected)
    {
        if (result.Field != expected || result.IsValid != (expected == SetupField.None) ||
            (expected != SetupField.None && string.IsNullOrWhiteSpace(result.Message)))
            throw new InvalidOperationException($"Expected validation field {expected}, received {result.Field}.");
    }
}
