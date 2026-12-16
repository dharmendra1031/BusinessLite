using System.IO;
using BusinessLite.Wpf;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace BusinessLite.Wpf.Tests;

[TestClass]
public sealed class StartupStorageTests
{
    [TestMethod]
    public void LocalStorageStartsOnlyWhenTheDataFolderCanBeOpened()
    {
        string root = Path.Combine(Path.GetTempPath(), "BusinessLite-Startup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string normal = Path.Combine(root, "Normal");
            Assert.IsTrue(Program.TryCreateDataFolder(normal));
            Assert.IsTrue(Directory.Exists(normal));
            string existing = Path.Combine(normal, "Existing.txt");
            File.WriteAllText(existing, "keep");
            Assert.IsTrue(Program.TryCreateDataFolder(normal));
            Assert.AreEqual("keep", File.ReadAllText(existing));

            string blocked = Path.Combine(root, "Blocked");
            File.WriteAllText(blocked, "unchanged");
            Assert.IsFalse(Program.TryCreateDataFolder(blocked));
            Assert.IsFalse(Program.TryCreateDataFolder(Path.Combine(blocked, "child")));
            Assert.AreEqual("unchanged", File.ReadAllText(blocked));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
