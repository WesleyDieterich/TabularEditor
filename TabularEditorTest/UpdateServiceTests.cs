using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.UIServices;

namespace TabularEditor
{
    [TestClass]
    public class UpdateServiceTests
    {
        [TestMethod]
        public void TestVersionCompareLogic()
        {
            var current = Version.Parse("2.13.41451.2342");

            // Same version:
            var check = VersionCheckResultExtension.DetermineUpdate(current, Version.Parse("2.13.41451.2342"));
            Assert.AreEqual(VersionCheckResult.NoNewVersion, check);
            Assert.IsFalse(check.UpdateAvailable());
            Assert.IsFalse(check.UpdateAvailable(true));

            // Lower version:
            check = VersionCheckResultExtension.DetermineUpdate(current, Version.Parse("2.13.41450.1253"));
            Assert.AreEqual(VersionCheckResult.NoNewVersion, check);
            Assert.IsFalse(check.UpdateAvailable());
            Assert.IsFalse(check.UpdateAvailable(true));

            // Patch available:
            check = VersionCheckResultExtension.DetermineUpdate(current, Version.Parse("2.13.42643.1064"));
            Assert.AreEqual(VersionCheckResult.PatchAvailable, check);
            Assert.IsTrue(check.UpdateAvailable());
            Assert.IsFalse(check.UpdateAvailable(true));

            // Minor available:
            check = VersionCheckResultExtension.DetermineUpdate(current, Version.Parse("2.14.3123.144"));
            Assert.AreEqual(VersionCheckResult.MinorAvailable, check);
            Assert.IsTrue(check.UpdateAvailable());
            Assert.IsTrue(check.UpdateAvailable(true));

            // Minor available:
            check = VersionCheckResultExtension.DetermineUpdate(current, Version.Parse("3.0.10433.4344"));
            Assert.AreEqual(VersionCheckResult.MajorAvailable, check);
            Assert.IsTrue(check.UpdateAvailable());
            Assert.IsTrue(check.UpdateAvailable(true));
        }

        [TestMethod]
        public void ParseReleaseJsonExtractsMsiZipUrlsAndSha256Hashes()
        {
            var json = @"{
                ""tag_name"": ""v1.4.2"",
                ""html_url"": ""https://github.com/WesleyDieterich/TabularEditor/releases/tag/v1.4.2"",
                ""body"": ""- **Windows Installer (MSI):** [TabularEditor.1.4.2.Installer.msi](https://example.com/TabularEditor.1.4.2.Installer.msi)\n  - SHA-256: `C933B8A3C78B177D438D853386DD82588C498AEBCE10D7F2F1F35E30E4BA6B9E`\n- **Portable ZIP:** [TabularEditor.1.4.2.Portable.zip](https://example.com/TabularEditor.1.4.2.Portable.zip)\n  - SHA-256: `E4B4F69C535F0A17FABA626C02383A3CFEFB28A8D556C053114AC7950D68EF68`"",
                ""assets"": [
                    { ""name"": ""TabularEditor.1.4.2.Installer.msi"", ""browser_download_url"": ""https://github.com/WesleyDieterich/TabularEditor/releases/download/v1.4.2/TabularEditor.1.4.2.Installer.msi"" },
                    { ""name"": ""TabularEditor.1.4.2.Portable.zip"", ""browser_download_url"": ""https://github.com/WesleyDieterich/TabularEditor/releases/download/v1.4.2/TabularEditor.1.4.2.Portable.zip"" }
                ]
            }";

            var info = UpdateService.ParseReleaseJson(json);
            Assert.IsNotNull(info);
            Assert.AreEqual("v1.4.2", info.TagName);
            Assert.AreEqual("1.4.2", info.VersionLabel);
            Assert.IsTrue(info.HasDownloadablePackage);
            Assert.AreEqual("TabularEditor.1.4.2.Installer.msi", info.MsiFileName);
            Assert.AreEqual("C933B8A3C78B177D438D853386DD82588C498AEBCE10D7F2F1F35E30E4BA6B9E", info.MsiExpectedSha256);
            Assert.AreEqual("TabularEditor.1.4.2.Portable.zip", info.ZipFileName);
            Assert.AreEqual("E4B4F69C535F0A17FABA626C02383A3CFEFB28A8D556C053114AC7950D68EF68", info.ZipExpectedSha256);
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.ReleaseNotes));
        }
    }
}
