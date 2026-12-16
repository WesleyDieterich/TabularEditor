using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.UIServices;

namespace TabularEditor
{
    [TestClass]
    public class PowerBiWorkspaceServiceTests
    {
        [TestMethod]
        public void ParseWorkspacesJsonSortsAlphabeticallyAndSkipsInvalidEntries()
        {
            const string json = @"{
                ""value"": [
                    { ""id"": ""2"", ""name"": ""Sales Analytics"" },
                    { ""id"": """", ""name"": ""MissingId"" },
                    { ""id"": ""1"", ""name"": ""Finance Core"" },
                    { ""id"": ""3"", ""name"": """" }
                ]
            }";

            var workspaces = PowerBiWorkspaceService.ParseWorkspacesJson(json);

            CollectionAssert.AreEqual(
                new[] { "Finance Core", "Sales Analytics" },
                workspaces.Select(w => w.Name).ToArray());
            CollectionAssert.AreEqual(
                new[] { "1", "2" },
                workspaces.Select(w => w.Id).ToArray());
        }

        [TestMethod]
        public void ParseSemanticModelsJsonSortsAlphabetically()
        {
            const string json = @"{
                ""value"": [
                    { ""id"": ""b"", ""name"": ""ms_vendas"" },
                    { ""id"": ""a"", ""name"": ""ms_comercial"" }
                ]
            }";

            var models = PowerBiWorkspaceService.ParseSemanticModelsJson(json);

            CollectionAssert.AreEqual(
                new[] { "ms_comercial", "ms_vendas" },
                models.Select(m => m.Name).ToArray());
        }

        [TestMethod]
        public void BuildXmlaEndpointEncodesWorkspaceName()
        {
            var endpoint = PowerBiWorkspaceService.BuildXmlaEndpoint("Finance & Sales");
            Assert.AreEqual("powerbi://api.powerbi.com/v1.0/myorg/Finance%20%26%20Sales", endpoint);
        }

        [TestMethod]
        public void PreferencesLoadsPowerBiDisplayNameFromJson()
        {
            const string json = @"{ ""PowerBiUserDisplayName"": ""Wesley Dieterich"" }";
            var loaded = Preferences.Load(json);
            Assert.AreEqual("Wesley Dieterich", loaded.PowerBiUserDisplayName);
        }
    }
}
