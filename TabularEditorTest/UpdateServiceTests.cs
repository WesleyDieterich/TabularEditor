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
                ""tag_name"": ""v1.5.1"",
                ""html_url"": ""https://github.com/WesleyDieterich/TabularEditorNext/releases/tag/v1.5.1"",
                ""body"": ""- **Windows Installer (MSI):** [TabularEditorNext.1.5.1.Installer.msi](https://example.com/TabularEditorNext.1.5.1.Installer.msi)\n  - SHA-256: `C933B8A3C78B177D438D853386DD82588C498AEBCE10D7F2F1F35E30E4BA6B9E`\n- **Portable ZIP:** [TabularEditorNext.1.5.1.Portable.zip](https://example.com/TabularEditorNext.1.5.1.Portable.zip)\n  - SHA-256: `E4B4F69C535F0A17FABA626C02383A3CFEFB28A8D556C053114AC7950D68EF68`"",
                ""assets"": [
                    { ""name"": ""TabularEditorNext.1.5.1.Installer.msi"", ""browser_download_url"": ""https://github.com/WesleyDieterich/TabularEditorNext/releases/download/v1.5.1/TabularEditorNext.1.5.1.Installer.msi"" },
                    { ""name"": ""TabularEditorNext.1.5.1.Portable.zip"", ""browser_download_url"": ""https://github.com/WesleyDieterich/TabularEditorNext/releases/download/v1.5.1/TabularEditorNext.1.5.1.Portable.zip"" }
                ]
            }";

            var info = UpdateService.ParseReleaseJson(json);
            Assert.IsNotNull(info);
            Assert.AreEqual("v1.5.1", info.TagName);
            Assert.AreEqual("1.5.1", info.VersionLabel);
            Assert.IsTrue(info.HasDownloadablePackage);
            Assert.AreEqual("TabularEditorNext.1.5.1.Installer.msi", info.MsiFileName);
            Assert.AreEqual("C933B8A3C78B177D438D853386DD82588C498AEBCE10D7F2F1F35E30E4BA6B9E", info.MsiExpectedSha256);
            Assert.AreEqual("TabularEditorNext.1.5.1.Portable.zip", info.ZipFileName);
            Assert.AreEqual("E4B4F69C535F0A17FABA626C02383A3CFEFB28A8D556C053114AC7950D68EF68", info.ZipExpectedSha256);
            Assert.IsFalse(string.IsNullOrWhiteSpace(info.ReleaseNotes));
        }
    }
}
