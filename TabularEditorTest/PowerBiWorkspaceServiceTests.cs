using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.UI;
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

        [TestMethod]
        public void TryExtractWorkspaceNameFromXmlaHandlesEncodedEndpointAndConnectionString()
        {
            Assert.AreEqual(
                "Finance & Sales",
                PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla("powerbi://api.powerbi.com/v1.0/myorg/Finance%20%26%20Sales"));

            Assert.AreEqual(
                "BI Corporate",
                PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla(
                    "Provider=MSOLAP;Data Source=powerbi://api.powerbi.com/v1.0/myorg/BI%20Corporate;Initial Catalog=Sales;"));

            Assert.IsNull(PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla("localhost:54321"));
            Assert.IsNull(PowerBiWorkspaceService.TryExtractWorkspaceNameFromXmla("asazure://brazilsouth.asazure.windows.net/myserver"));
        }

        [TestMethod]
        public void ParseRefreshHistoryJsonParsesEntriesAttemptsAndSortsNewestFirst()
        {
            const string json = @"{
                ""value"": [
                    {
                        ""requestId"": ""req-old"",
                        ""id"": 101,
                        ""refreshType"": ""Scheduled"",
                        ""startTime"": ""2026-05-01T08:00:00Z"",
                        ""endTime"": ""2026-05-01T08:05:30Z"",
                        ""status"": ""Completed""
                    },
                    {
                        ""requestId"": ""req-new"",
                        ""id"": 102,
                        ""refreshType"": ""ViaXmlaEndpoint"",
                        ""startTime"": ""2026-05-02T10:15:00Z"",
                        ""endTime"": ""2026-05-02T10:16:00Z"",
                        ""status"": ""Failed"",
                        ""serviceExceptionJson"": ""{\""errorCode\"":\""ModelRefreshFailed\"",\""errorDescription\"":\""Column not found\""}"",
                        ""refreshAttempts"": [
                            {
                                ""attemptId"": 1,
                                ""startTime"": ""2026-05-02T10:15:00Z"",
                                ""endTime"": ""2026-05-02T10:16:00Z"",
                                ""type"": ""Data""
                            }
                        ]
                    }
                ]
            }";

            var entries = PowerBiWorkspaceService.ParseRefreshHistoryJson(json);

            Assert.AreEqual(2, entries.Count);
            Assert.AreEqual("req-new", entries[0].RequestId);
            Assert.AreEqual("ViaXmlaEndpoint", entries[0].RefreshType);
            Assert.AreEqual("Failed", entries[0].Status);
            Assert.AreEqual(1, entries[0].RefreshAttempts.Count);
            Assert.AreEqual("Data", entries[0].RefreshAttempts[0].Type);
            Assert.AreEqual("req-old", entries[1].RequestId);
            Assert.AreEqual("Scheduled", entries[1].RefreshType);
        }

        [TestMethod]
        public void ParseRefreshExecutionDetailsJsonExtractsObjectsAndMessages()
        {
            const string json = @"{
                ""type"": ""Full"",
                ""commitMode"": ""transactional"",
                ""status"": ""Completed"",
                ""extendedStatus"": ""Completed"",
                ""numberOfAttempts"": 1,
                ""objects"": [
                    { ""table"": ""Sales"", ""partition"": ""Sales_2026"", ""status"": ""Completed"" },
                    { ""table"": ""Calendar"", ""status"": ""Completed"" }
                ],
                ""messages"": [
                    { ""type"": ""Warning"", ""code"": ""0x01"", ""message"": ""Minor warning"" }
                ]
            }";

            var details = PowerBiWorkspaceService.ParseRefreshExecutionDetailsJson(json);

            Assert.IsNotNull(details);
            Assert.AreEqual("Full", details.Type);
            Assert.AreEqual(2, details.Objects.Count);
            Assert.AreEqual("Partition: Sales / Sales_2026", details.Objects[0].DisplayName);
            Assert.AreEqual("Table: Calendar", details.Objects[1].DisplayName);
            Assert.AreEqual(1, details.Messages.Count);
            StringAssert.Contains(details.Messages[0], "Minor warning");
        }

        [TestMethod]
        public void FormatServiceExceptionExtractsErrorCodeAndDescription()
        {
            const string errorJson = @"{""errorCode"":""DM_GWPipeline_Gateway_Timeout"",""errorDescription"":""Gateway timed out.""}";
            var formatted = PowerBiWorkspaceService.FormatServiceException(errorJson);

            StringAssert.Contains(formatted, "DM_GWPipeline_Gateway_Timeout");
            StringAssert.Contains(formatted, "Gateway timed out.");
        }

        [TestMethod]
        public void BuildMergedEntriesScopesToCurrentModelAndMergesMatchingXmlaRefresh()
        {
            var current = new RefreshHistory.ModelContext
            {
                ModelName = "Sales",
                WorkspaceId = "ws-1",
                DatasetId = "ds-1",
                IsConnected = true
            };

            var start = new DateTime(2026, 5, 2, 10, 0, 0);
            var apiScheduled = RefreshHistory.Entry.FromPowerBi(current,
                new PowerBiRefreshEntry("req-sched", "1", "Scheduled", "Completed", null, start.AddHours(-2), start.AddHours(-2).AddMinutes(3), null));
            var apiXmla = RefreshHistory.Entry.FromPowerBi(current,
                new PowerBiRefreshEntry("req-xmla", "2", "ViaXmlaEndpoint", "Completed", null, start.AddSeconds(4), start.AddSeconds(20), null));

            var localMatching = RefreshHistory.Entry.CreateSession(current.ModelKey, "Sales", new[] { "Table: FactSales" }, "Full", "Manual", "{ \"refresh\": {} }");
            localMatching.Clock.Stop();
            localMatching.StartTime = start;
            localMatching.EndTime = start.AddSeconds(18);
            localMatching.Status = "Completed";

            var otherModelSession = RefreshHistory.Entry.CreateSession("pbi:ws-1:ds-other", "Finance", new[] { "Entire model" }, "Full", "Manual", "{ \"refresh\": {} }");
            otherModelSession.Clock.Stop();
            otherModelSession.StartTime = start.AddMinutes(5);
            otherModelSession.Status = "Completed";

            var merged = RefreshHistory.BuildMergedEntries(
                current,
                new List<RefreshHistory.Entry> { apiScheduled, apiXmla },
                new List<RefreshHistory.Entry> { localMatching, otherModelSession });

            Assert.AreEqual(2, merged.Count);
            Assert.AreEqual("req-xmla", merged[0].RequestId);
            Assert.AreEqual("Table: FactSales", merged[0].ScopeDisplay);
            Assert.AreEqual("Full", merged[0].Mode);
            Assert.AreEqual("{ \"refresh\": {} }", merged[0].Command);
            Assert.AreEqual("req-sched", merged[1].RequestId);
            Assert.AreEqual("Scheduled", merged[1].TypeDisplay);
        }

        [TestMethod]
        public void MatchPartitionsToRefreshWindowFiltersByTimeRangeAndSorts()
        {
            var start = new DateTime(2026, 5, 2, 10, 0, 0);
            var end = new DateTime(2026, 5, 2, 10, 3, 0);

            var snapshots = new[]
            {
                new RefreshHistory.PartitionRefreshSnapshot("Sales", "Sales_2026", "Ready", start.AddMinutes(2)),
                new RefreshHistory.PartitionRefreshSnapshot("Calendar", "Calendar", "Ready", end.AddSeconds(4)),
                new RefreshHistory.PartitionRefreshSnapshot("Products", "Products", "Ready", start.AddHours(-1)),
                new RefreshHistory.PartitionRefreshSnapshot("Empty", "Empty", "NoData", null)
            };

            var matched = RefreshHistory.MatchPartitionsToRefreshWindow(snapshots, start, end);

            CollectionAssert.AreEqual(
                new[] { "Calendar", "Sales" },
                matched.Select(p => p.TableName).ToArray());
        }

        [TestMethod]
        public void PowerBiApiExceptionIncludesErrorCodeAndMessageFromJsonBody()
        {
            var body = @"{ ""error"": { ""code"": ""InvalidRequest"", ""message"": ""Report does not have datasources."" } }";
            var detail = PowerBiWorkspaceService.ExtractApiErrorDetail(body);
            Assert.AreEqual("InvalidRequest: Report does not have datasources.", detail);

            var pbiBody = @"{ ""error"": { ""code"": ""PowerBIEntityNotFound"", ""pbi.error"": { ""code"": ""PowerBIEntityNotFound"", ""details"": [{ ""detail"": { ""value"": ""Paginated report has no datasources"" } }] } } }";
            var pbiDetail = PowerBiWorkspaceService.ExtractApiErrorDetail(pbiBody);
            Assert.AreEqual("PowerBIEntityNotFound: Paginated report has no datasources", pbiDetail);
        }

        [TestMethod]
        public void ParseRdlDatasourcesMatchesPowerBiXmlaAndHandlesEmptySubreport()
        {
            var subreportXml = "<Report xmlns=\"http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition\"><Body /></Report>";
            var emptyDs = PowerBiWorkspaceService.ParseRdlDatasources(System.Text.Encoding.UTF8.GetBytes(subreportXml));
            Assert.AreEqual(0, emptyDs.Count);

            var rdlXml = @"<Report xmlns=""http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition"">
                <DataSources>
                    <DataSource Name=""PbiModel"">
                        <ConnectionProperties>
                            <DataProvider>PBIDATASET</DataProvider>
                            <ConnectString>Data Source=powerbi://api.powerbi.com/v1.0/myorg/Finance;Initial Catalog=SalesModel</ConnectString>
                        </ConnectionProperties>
                    </DataSource>
                </DataSources>
            </Report>";
            var parsed = PowerBiWorkspaceService.ParseRdlDatasources(System.Text.Encoding.UTF8.GetBytes(rdlXml));
            Assert.AreEqual(1, parsed.Count);
            Assert.IsTrue(PowerBiWorkspaceService.PaginatedReportMatchesSemanticModel(parsed, "Finance", "11111111-1111-1111-1111-111111111111", "SalesModel"));
            Assert.IsFalse(PowerBiWorkspaceService.PaginatedReportMatchesSemanticModel(parsed, "OtherWs", "11111111-1111-1111-1111-111111111111", "SalesModel"));
        }
    }
}
