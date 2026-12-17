using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.ModelOverview;
using TabularEditor.UIServices;

namespace TabularEditor
{
    [TestClass]
    public class ModelOverviewTests
    {
        [TestMethod]
        public void SummaryComputesExactModelCountsAndTomDataSources()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var t1 = model.AddTable("Sales");
            var c1 = t1.AddDataColumn("DateKey");
            t1.AddDataColumn("Amount");
            t1.AddMeasure("Total Sales", "SUM(Sales[Amount])");
            t1.AddMeasure("Sales Count", "COUNTROWS(Sales)");

            var t2 = model.AddTable("Calendar");
            var c2 = t2.AddDataColumn("DateKey");
            var rel = model.AddRelationship();
            rel.FromColumn = c1;
            rel.ToColumn = c2;

            model.AddCalculationGroup("Time Intelligence");
            var expr = model.AddExpression("GoldLakeUrl");
            expr.Expression = "\"https://onelake.dfs.fabric.microsoft.com/ws/lh\"";
            model.AddRole("Sales Readers");

            var summary = ModelOverviewSummary.FromModel(model, "Sales Model");

            Assert.AreEqual("Sales Model", summary.ModelName);
            Assert.AreEqual(3, summary.TableCount);
            Assert.AreEqual(5, summary.ColumnCount); // Sales(2) + Calendar(1) + CalcGroup(Name + Ordinal)
            Assert.AreEqual(2, summary.MeasureCount);
            Assert.AreEqual(1, summary.RelationshipCount);
            Assert.AreEqual(1, summary.CalculationGroupCount);
            Assert.AreEqual(1, summary.SharedExpressionCount);
            Assert.AreEqual(1, summary.RoleCount);
            Assert.IsTrue(summary.PartitionCount >= 3);
            Assert.IsTrue(summary.DataSources.Any(d => d.Name == "GoldLakeUrl" && d.Kind == "Shared Expression"));
        }

        [TestMethod]
        public void ParseDatasourcesJsonAndMergeWithSummary()
        {
            const string json = @"{
                ""value"": [
                    {
                        ""datasourceType"": ""Sql"",
                        ""connectionDetails"": { ""server"": ""sql01.corp.local"", ""database"": ""DW_Sales"" },
                        ""gatewayId"": ""gw-1""
                    },
                    {
                        ""datasourceType"": ""Web"",
                        ""connectionDetails"": { ""url"": ""https://api.example.com/rates"" }
                    }
                ]
            }";

            var serviceSources = PowerBiWorkspaceService.ParseDatasourcesJson(json);
            Assert.AreEqual(2, serviceSources.Count);
            Assert.AreEqual("sql01.corp.local / DW_Sales", serviceSources[0].DisplayConnection);
            Assert.AreEqual("https://api.example.com/rates", serviceSources[1].DisplayConnection);

            var handler = new TabularModelHandler(1500);
            var summary = ModelOverviewSummary.FromModel(handler.Model, "M").WithServiceDatasources(serviceSources);

            Assert.AreEqual(2, summary.DataSources.Count(d => d.Origin == "Power BI Service"));
            Assert.IsTrue(summary.DataSources.Any(d => d.Kind == "Sql" && d.Details == "sql01.corp.local / DW_Sales"));
            Assert.IsTrue(summary.DataSources.Any(d => d.Kind == "Web" && d.Details == "https://api.example.com/rates"));
        }

        [TestMethod]
        public void ParseReportsJsonDistinguishesNormalAndPaginatedReports()
        {
            const string json = @"{
                ""value"": [
                    { ""id"": ""r1"", ""name"": ""Sales Dashboard"", ""reportType"": ""PowerBIReport"", ""datasetId"": ""ds-123"" },
                    { ""id"": ""r2"", ""name"": ""Invoice Print"", ""reportType"": ""PaginatedReport"" }
                ]
            }";

            var reports = PowerBiWorkspaceService.ParseReportsJson(json, "ws-1", "Commercial");

            Assert.AreEqual(2, reports.Count);
            Assert.IsFalse(reports[0].IsPaginated);
            Assert.AreEqual("ds-123", reports[0].DatasetId);
            Assert.IsTrue(reports[1].IsPaginated);
            Assert.AreEqual("", reports[1].DatasetId);
        }

        [TestMethod]
        public void PaginatedReportMatchesNativeSobePrefixDirectIdAndXmlaEndpoint()
        {
            const string dsId = "a1b2c3d4-0000-1111-2222-333344445555";

            // Native Power BI Semantic Model binding (pbiazure:// + sobe_wowvirtualserver-<datasetId>)
            var nativeSources = new[]
            {
                new PowerBiDatasetDatasource("PBI", "AnalysisServices", "pbiazure://api.powerbi.com/", "sobe_wowvirtualserver-" + dsId, null, null, null)
            };
            Assert.IsTrue(PowerBiWorkspaceService.PaginatedReportMatchesSemanticModel(nativeSources, "BI Core", dsId, "Sales"));

            // XMLA endpoint binding
            var xmlaSources = new[]
            {
                new PowerBiDatasetDatasource("XMLA", "AnalysisServices", "powerbi://api.powerbi.com/v1.0/myorg/BI%20Core", "Sales", null, null, null)
            };
            Assert.IsTrue(PowerBiWorkspaceService.PaginatedReportMatchesSemanticModel(xmlaSources, "BI Core", dsId, "Sales"));

            // Unrelated semantic model
            var otherSources = new[]
            {
                new PowerBiDatasetDatasource("Other", "AnalysisServices", "pbiazure://api.powerbi.com/", "sobe_wowvirtualserver-99999999-9999-9999-9999-999999999999", null, null, null)
            };
            Assert.IsFalse(PowerBiWorkspaceService.PaginatedReportMatchesSemanticModel(otherSources, "BI Core", dsId, "Sales"));
        }
    }
}
