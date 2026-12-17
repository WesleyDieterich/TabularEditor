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

        [TestMethod]
        public void PbixLayoutParserExtractsColumnsMeasuresHierarchiesAndModelExtensionsDax()
        {
            const string layoutJson = @"{
                ""config"": ""{\""modelExtensions\"":[{\""entities\"":[{\""measures\"":[{\""name\"":\""LocalMargin\"",\""expression\"":\""DIVIDE([Receita], [Custo])\""}]}]}]}"",
                ""sections"": [
                    {
                        ""visualContainers"": [
                            {
                                ""config"": ""{\""singleVisual\"":{\""prototypeQuery\"":{\""From\"":[{\""Name\"":\""s\"",\""Entity\"":\""Sales\""}],\""Select\"":[{\""Column\"":{\""Expression\"":{\""SourceRef\"":{\""Source\"":\""s\""}},\""Property\"":\""Amount\""}},{\""Measure\"":{\""Expression\"":{\""SourceRef\"":{\""Entity\"":\""_measures\""}},\""Property\"":\""Total\""}},{\""Hierarchy\"":{\""Expression\"":{\""SourceRef\"":{\""Entity\"":\""Calendar\""}},\""Hierarchy\"":\""YMD\""}}]}}}""
                            }
                        ]
                    }
                ]
            }";

            var refs = PbixLayoutParser.ParseLayoutJson(layoutJson, "Exec Dashboard", "BI");

            Assert.IsTrue(refs.Any(r => r.Kind == ReportReferenceKind.Column && r.TableName == "Sales" && r.ObjectName == "Amount"));
            Assert.IsTrue(refs.Any(r => r.Kind == ReportReferenceKind.Measure && r.TableName == "_measures" && r.ObjectName == "Total"));
            Assert.IsTrue(refs.Any(r => r.Kind == ReportReferenceKind.Hierarchy && r.TableName == "Calendar" && r.ObjectName == "YMD"));
            Assert.IsTrue(refs.Any(r => r.Kind == ReportReferenceKind.Measure && r.ObjectName == "Receita"),
                "Report-level modelExtensions DAX references must be extracted.");
            Assert.IsTrue(refs.Any(r => r.Kind == ReportReferenceKind.Measure && r.ObjectName == "Custo"),
                "Report-level modelExtensions DAX references must be extracted.");
        }

        [TestMethod]
        public void RdlReportParserExtractsDaxAndMdxReferencesFromPaginatedReports()
        {
            const string rdlXml = @"<?xml version=""1.0"" encoding=""utf-8""?>
<Report xmlns=""http://schemas.microsoft.com/sqlserver/reporting/2016/01/reportdefinition"">
  <DataSets>
    <DataSet Name=""DaxSet"">
      <Query>
        <CommandText>
          -- Comment with [IgnoredMeasure]
          EVALUATE SUMMARIZECOLUMNS('Cliente'[UF], ""Total"", [Receita Liquida])
        </CommandText>
      </Query>
    </DataSet>
    <DataSet Name=""MdxSet"">
      <Query>
        <CommandText>SELECT {[Measures].[Margem]} ON COLUMNS FROM [Model]</CommandText>
      </Query>
    </DataSet>
  </DataSets>
</Report>";

            var refs = RdlReportParser.ParseRdlXml(rdlXml, "Invoice Print", "Finance");

            Assert.IsTrue(refs.Any(r => r.IsPaginated && r.TableName == "Cliente" && r.ObjectName == "UF"));
            Assert.IsTrue(refs.Any(r => r.IsPaginated && r.ObjectName == "Receita Liquida"));
            Assert.IsTrue(refs.Any(r => r.IsPaginated && r.ObjectName == "Margem"));
            Assert.IsFalse(refs.Any(r => r.ObjectName == "IgnoredMeasure"), "DAX comments must be ignored.");
        }

        [TestMethod]
        public void UsageAnalyzerClassifiesDirectIndirectBridgeTablesSortByRlsAndUnused()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;

            var sales = model.AddTable("Sales");
            var salesAmount = sales.AddDataColumn("Amount");
            var salesDateKey = sales.AddDataColumn("DateKey");
            var salesCustKey = sales.AddDataColumn("CustKey");
            var salesPromoKey = sales.AddDataColumn("PromoKey");
            var salesUnused = sales.AddDataColumn("UnusedCol");
            var measureB = sales.AddMeasure("Measure B", "SUM(Sales[Amount])");
            var measureA = sales.AddMeasure("Measure A", "[Measure B] * 1.1");

            var cal = model.AddTable("Calendar");
            var calDateKey = cal.AddDataColumn("DateKey");
            var calMonthName = cal.AddDataColumn("MonthName");
            var calMonthNum = cal.AddDataColumn("MonthNumber");
            calMonthName.SortByColumn = calMonthNum;

            var cust = model.AddTable("Customer");
            var custKey = cust.AddDataColumn("CustKey");
            var custGeoKey = cust.AddDataColumn("GeoKey");

            var geo = model.AddTable("Geography");
            var geoKey = geo.AddDataColumn("GeoKey");
            var geoCountry = geo.AddDataColumn("Country");

            // Hanging unused dimension table linked to Sales
            var promo = model.AddTable("LegacyPromo");
            var promoKey = promo.AddDataColumn("PromoKey");
            promo.AddDataColumn("PromoName");

            var r1 = model.AddRelationship(); r1.FromColumn = salesDateKey; r1.ToColumn = calDateKey;
            var r2 = model.AddRelationship(); r2.FromColumn = salesCustKey; r2.ToColumn = custKey;
            var r3 = model.AddRelationship(); r3.FromColumn = custGeoKey; r3.ToColumn = geoKey;
            var r4 = model.AddRelationship(); r4.FromColumn = salesPromoKey; r4.ToColumn = promoKey;

            var directRefs = new[]
            {
                new ReportObjectReference("Invoice", "Finance", true, "Sales", "Measure A", ReportReferenceKind.Measure),
                new ReportObjectReference("Exec", "BI", false, "Calendar", "MonthName", ReportReferenceKind.Column),
                new ReportObjectReference("Exec", "BI", false, "Geography", "Country", ReportReferenceKind.Column)
            };

            var result = ModelUsageAnalyzer.Analyze(model, directRefs);

            UsageStatus StatusOf(ITabularNamedObject obj) =>
                result.Items.Single(i => ReferenceEquals(i.Target, obj)).Status;

            Assert.IsTrue(result.IsComplete);
            Assert.AreEqual(UsageStatus.Direct, StatusOf(measureA));
            Assert.AreEqual(UsageStatus.Direct, StatusOf(calMonthName));
            Assert.AreEqual(UsageStatus.Direct, StatusOf(geoCountry));

            // Indirect via DAX, SortByColumn, and relationships/bridge table
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(measureB));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(salesAmount));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(sales));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(cal));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(calMonthNum));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(salesDateKey));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(calDateKey));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(cust)); // bridge table between Geography and Sales
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(custKey));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(custGeoKey));

            // Unused: hanging dimension & unreferenced columns stay Unused!
            Assert.AreEqual(UsageStatus.Unused, StatusOf(promo));
            Assert.AreEqual(UsageStatus.Unused, StatusOf(promoKey));
            Assert.AreEqual(UsageStatus.Unused, StatusOf(salesPromoKey));
            Assert.AreEqual(UsageStatus.Unused, StatusOf(salesUnused));

            // Warnings flip IsComplete to false
            var incomplete = ModelUsageAnalyzer.Analyze(model, directRefs, new[] { "Report X: HTTP 403" });
            Assert.IsFalse(incomplete.IsComplete);
        }

        [TestMethod]
        public void ApplyHideAndApplyDeleteMutateInMemoryWithSingleUndoTransaction()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var t1 = model.AddTable("Sales");
            var cUnused = t1.AddDataColumn("UnusedCol");
            var mUnused = t1.AddMeasure("UnusedMeasure", "1");
            var tUnused = model.AddTable("OldTable");
            var cChild = tUnused.AddDataColumn("ChildCol");

            var analysis = ModelUsageAnalyzer.Analyze(model, Enumerable.Empty<ReportObjectReference>());
            var toHide = analysis.Items.Where(i => ReferenceEquals(i.Target, cUnused) || ReferenceEquals(i.Target, mUnused)).ToList();

            var hidePreview = ModelUsageActions.PrepareHide(handler, toHide);
            Assert.AreEqual(2, hidePreview.Count(p => p.CanApply));

            var hiddenCount = ModelUsageActions.ApplyHide(handler, hidePreview);
            Assert.AreEqual(2, hiddenCount);
            Assert.IsTrue(cUnused.IsHidden);
            Assert.IsTrue(mUnused.IsHidden);

            // Single undo restores both hidden flags
            handler.UndoManager.Undo();
            Assert.IsFalse(cUnused.IsHidden);
            Assert.IsFalse(mUnused.IsHidden);

            // Delete child + parent table together without crashing, undoable in a single transaction
            var toDelete = analysis.Items.Where(i =>
                ReferenceEquals(i.Target, tUnused) ||
                ReferenceEquals(i.Target, cChild) ||
                ReferenceEquals(i.Target, mUnused)).ToList();

            var deletePreview = ModelUsageActions.PrepareDelete(handler, toDelete);
            Assert.IsTrue(deletePreview.All(p => p.CanApply));

            var deletedCount = ModelUsageActions.ApplyDelete(handler, deletePreview);
            Assert.AreEqual(3, deletedCount);
            Assert.IsTrue(tUnused.IsRemoved);
            Assert.IsTrue(cChild.IsRemoved);
            Assert.IsTrue(mUnused.IsRemoved);
            Assert.IsFalse(model.Tables.Contains("OldTable"));

            // Single undo restores deleted objects
            handler.UndoManager.Undo();
            Assert.IsTrue(model.Tables.Contains("OldTable"));
            Assert.IsTrue(t1.Measures.Contains("UnusedMeasure"));
        }

        [TestMethod]
        public void UsageAnalyzerMarksCalculationItemDependenciesAsIndirect()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var cal = model.AddTable("Calendar");
            var calDate = cal.AddDataColumn("Date");
            var sales = model.AddTable("Sales");
            var salesAmount = sales.AddDataColumn("Amount");
            var totalSales = sales.AddMeasure("Total Sales", "SUM(Sales[Amount])");
            var cg = model.AddCalculationGroup("Time Intelligence");
            cg.AddCalculationItem("YTD", "CALCULATE([Total Sales], DATESYTD(Calendar[Date]))");

            var directRefs = new[]
            {
                new ReportObjectReference("Exec", "BI", false, "Time Intelligence", cg.Columns.First().Name, ReportReferenceKind.Column)
            };

            var result = ModelUsageAnalyzer.Analyze(model, directRefs);
            UsageStatus StatusOf(ITabularNamedObject obj) =>
                result.Items.Single(i => ReferenceEquals(i.Target, obj)).Status;

            Assert.AreEqual(UsageStatus.Indirect, StatusOf(totalSales), "Measure referenced by calculation item must be Indirect.");
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(salesAmount), "Column referenced transitively by calculation item must be Indirect.");
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(calDate), "Calendar[Date] referenced by calculation item must be Indirect.");
        }

        [TestMethod]
        public void UsageAnalyzerMarksRlsSecurityTableAndJoinKeysAsIndirect()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var sales = model.AddTable("Sales");
            var salesAmount = sales.AddDataColumn("Amount");
            var salesRegionKey = sales.AddDataColumn("RegionKey");

            var sec = model.AddTable("RegionSecurity");
            var secRegionKey = sec.AddDataColumn("RegionKey");
            var secEmail = sec.AddDataColumn("UserEmail");

            var rel = model.AddRelationship();
            rel.FromColumn = salesRegionKey;
            rel.ToColumn = secRegionKey;

            var role = model.AddRole("RegionalManagers");
            role.RowLevelSecurity[sec] = "RegionSecurity[UserEmail] = USERPRINCIPALNAME()";

            var directRefs = new[]
            {
                new ReportObjectReference("SalesRpt", "BI", false, "Sales", "Amount", ReportReferenceKind.Column)
            };

            var result = ModelUsageAnalyzer.Analyze(model, directRefs);
            UsageStatus StatusOf(ITabularNamedObject obj) =>
                result.Items.Single(i => ReferenceEquals(i.Target, obj)).Status;

            Assert.AreEqual(UsageStatus.Direct, StatusOf(salesAmount));
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(sec), "RLS security table connected to used fact table must be Indirect.");
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(secEmail), "Column referenced in RLS filter expression must be Indirect.");
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(secRegionKey), "Security table join key must be Indirect.");
            Assert.AreEqual(UsageStatus.Indirect, StatusOf(salesRegionKey), "Fact table join key to security table must be Indirect.");
        }

        [TestMethod]
        public void ExportHttpClientAllowsFull60SecondPerReportTimeout()
        {
            Assert.AreEqual(System.Threading.Timeout.InfiniteTimeSpan, PowerBiWorkspaceService.ExportHttpClientTimeout);
        }
    }
}
