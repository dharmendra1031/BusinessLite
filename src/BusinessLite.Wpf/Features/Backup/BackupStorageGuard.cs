using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace BusinessLite.Wpf;

// Conservative Windows development-host preflight. Do not change existing ACLs
// silently. Installer must provision protected storage for production.
internal static class BackupStorageGuard
{
    internal static void RequirePrivateStorage(string database)
    {
        database = Path.GetFullPath(database);
        using var identity = WindowsIdentity.GetCurrent();
        var user = identity.User ?? throw new UnauthorizedAccessException("Windows user unavailable.");
        var trusted = new HashSet<string>(StringComparer.Ordinal)
        {
            user.Value,
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null).Value,
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null).Value
        };
        var directory = new DirectoryInfo(Path.GetDirectoryName(database)!);
        for (DirectoryInfo? ancestor = directory; ancestor is not null; ancestor = ancestor.Parent)
            if ((ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Backup staging must not use directory links.");
        var file = new FileInfo(database);
        if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
            throw new UnauthorizedAccessException("Backup source must not use a file link.");
        Check(directory.GetAccessControl(), trusted);
        Check(file.GetAccessControl(), trusted);
        foreach (string suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = new FileInfo(database + suffix);
            if (!sidecar.Exists) continue;
            if ((sidecar.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new UnauthorizedAccessException("Unexpected database sidecar.");
            Check(sidecar.GetAccessControl(), trusted);
        }
    }

    private static void Check(FileSystemSecurity security, HashSet<string> trusted)
    {
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !trusted.Contains(owner.Value))
            throw new UnauthorizedAccessException("Private storage owner required.");
        // Reject a null DACL; it grants access to everyone.
        var raw = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
        if (raw.DiscretionaryAcl is null)
            throw new UnauthorizedAccessException("Private storage ACL required.");
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow && !trusted.Contains(rule.IdentityReference.Value))
                throw new UnauthorizedAccessException("Private storage ACL required.");
        }
    }
}
