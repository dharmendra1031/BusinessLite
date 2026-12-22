namespace BusinessLite.Core.Setup;

public enum SetupField
{
    None,
    DeveloperUsername,
    DeveloperPassword,
    DeveloperName,
    BusinessName,
    BusinessType,
    BusinessProfile,
    OwnerUsername,
    OwnerName,
    OwnerPassword
}

public readonly record struct SetupValidationResult(SetupField Field, string Message)
{
    public bool IsValid => Field == SetupField.None;

    public static SetupValidationResult Valid => new(SetupField.None, string.Empty);
}

// Shared form rules; authoritative authentication and persistence still validate independently.
public static class SetupValidation
{
    public static SetupValidationResult ValidateDeveloper(
        bool commissioning, string username, int passwordLength, string displayName)
    {
        if (string.IsNullOrWhiteSpace(username))
            return new(SetupField.DeveloperUsername, "Enter the developer username.");

        if (passwordLength == 0)
            return new(SetupField.DeveloperPassword, "Enter the developer password.");

        if (commissioning && passwordLength < Passwords.MinimumLength)
            return new(SetupField.DeveloperPassword, $"Choose a developer password with at least {Passwords.MinimumLength} characters.");

        if (commissioning && string.IsNullOrWhiteSpace(displayName))
            return new(SetupField.DeveloperName, "Enter the developer display name.");

        return SetupValidationResult.Valid;
    }

    public static SetupValidationResult ValidateBusiness(
        string name, string type, ShopProfile? profile, string ownerUsername,
        string ownerName, bool useExistingOwner, int ownerPasswordLength,
        int developerPasswordLength)
    {
        var result = ValidateBusiness(name, type, profile, ownerUsername, ownerName, useExistingOwner, ownerPasswordLength);
        return !result.IsValid || developerPasswordLength != 0
            ? result : new(SetupField.DeveloperPassword, "Enter the developer password.");
    }

    internal static SetupValidationResult ValidateBusiness(
        string name, string type, ShopModules modules, string ownerUsername,
        string ownerName, bool useExistingOwner, int ownerPasswordLength)
    {
        var result = ValidateBusiness(name, type, ShopProfile.ProductOnly, ownerUsername,
            ownerName, useExistingOwner, ownerPasswordLength);
        if (!result.IsValid) return result;
        return DeveloperSetup.ModuleDependencyError(modules) is string error
            ? new(SetupField.BusinessProfile, error) : SetupValidationResult.Valid;
    }

    internal static SetupValidationResult ValidateBusiness(
        string name, string type, ShopProfile? profile, string ownerUsername,
        string ownerName, bool useExistingOwner, int ownerPasswordLength)
    {
        if (string.IsNullOrWhiteSpace(name))
            return new(SetupField.BusinessName, "Enter the business name.");

        if (string.IsNullOrWhiteSpace(type))
            return new(SetupField.BusinessType, "Enter the business type.");

        if (profile is null || !Enum.IsDefined(profile.Value))
            return new(SetupField.BusinessProfile, "Select a business profile.");

        if (string.IsNullOrWhiteSpace(ownerUsername))
            return new(SetupField.OwnerUsername, "Enter the owner username.");

        if (!useExistingOwner && string.IsNullOrWhiteSpace(ownerName))
            return new(SetupField.OwnerName, "Enter the owner display name.");

        if (ownerPasswordLength == 0)
            return new(SetupField.OwnerPassword, "Enter the owner password.");

        if (!useExistingOwner && ownerPasswordLength < Passwords.MinimumLength)
            return new(SetupField.OwnerPassword, $"Choose an owner password with at least {Passwords.MinimumLength} characters.");

        return SetupValidationResult.Valid;
    }
}
