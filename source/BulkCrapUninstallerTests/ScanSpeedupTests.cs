using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using UninstallTools;
using UninstallTools.Factory;
using UninstallTools.Factory.InfoAdders;

namespace BulkCrapUninstallerTests
{
    /// <summary>Checks for the faster scan paths: they must give the same answers as the code they replaced.</summary>
    [TestClass]
    public class ScanSpeedupTests
    {
        private string _dir;

        [TestInitialize]
        public void Setup()
        {
            _dir = Path.Combine(Path.GetTempPath(), "ouro-scan-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TestCleanup]
        public void Cleanup() => Directory.Delete(_dir, true);

        [TestMethod]
        public void FileContainsBytes_FindsMarkerSplitBetweenReads()
        {
            var marker = Encoding.ASCII.GetBytes("Nullsoft");
            // 64 KiB read buffer: put the marker across the first boundary
            var data = new byte[200_000];
            Array.Copy(marker, 0, data, 64 * 1024 - 3, marker.Length);
            var split = Path.Combine(_dir, "split.exe");
            File.WriteAllBytes(split, data);
            Assert.IsTrue(UninstallerTypeAdder.FileContainsBytes(split, marker));

            var none = Path.Combine(_dir, "none.exe");
            File.WriteAllBytes(none, new byte[200_000]);
            Assert.IsFalse(UninstallerTypeAdder.FileContainsBytes(none, marker));

            var small = Path.Combine(_dir, "small.exe");
            File.WriteAllBytes(small, Encoding.ASCII.GetBytes("MZ\r\nNullsoft Install System"));
            Assert.IsTrue(UninstallerTypeAdder.FileContainsBytes(small, marker));
        }

        [TestMethod]
        public void Cache_KeepsExistingSortedExecutables()
        {
            var exe = Path.Combine(_dir, "app.exe");
            File.WriteAllBytes(exe, new byte[] { 1 });
            var gone = Path.Combine(_dir, "gone.exe");
            var cacheFile = Path.Combine(_dir, "cache.xml");

            var cache = new ApplicationUninstallerFactoryCache(cacheFile);
            cache.TryCacheItem(new ApplicationUninstallerEntry
            {
                RawDisplayName = "Test App",
                InstallLocation = _dir,
                SortedExecutables = new[] { exe, gone }
            });
            cache.Save();

            var loaded = new ApplicationUninstallerFactoryCache(cacheFile);
            loaded.Read();
            var probe = new ApplicationUninstallerEntry { RawDisplayName = "Test App", InstallLocation = _dir };
            var hit = loaded.TryGetCachedItem(probe);
            Assert.IsNotNull(hit);
            CollectionAssert.AreEqual(new[] { exe }, hit.GetSortedExecutables().ToArray());
        }
    }
}
