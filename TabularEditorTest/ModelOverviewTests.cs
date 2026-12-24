using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TOMWrapper;
using TabularEditor.UI.Dialogs;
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

        [TestMethod]
        public void ParseFabricReportDefinitionJsonAndPbirPartsExtractsVisualAndExtensionReferences()
        {
            var visualJson = @"{
              ""visual"": {
                ""visualType"": ""clusteredColumnChart"",
                ""query"": {
                  ""queryState"": {
                    ""Category"": {
                      ""projections"": [
                        { ""field"": { ""Column"": { ""Expression"": { ""SourceRef"": { ""Entity"": ""Customer"" } }, ""Property"": ""Region"" } } }
                      ]
                    },
                    ""Y"": {
                      ""projections"": [
                        { ""field"": { ""Measure"": { ""Expression"": { ""SourceRef"": { ""Entity"": ""Sales"" } }, ""Property"": ""Total Sales"" } } }
                      ]
                    }
                  }
                }
              }
            }";

            var extensionsJson = @"{
              ""entities"": [
                {
                  ""name"": ""Sales"",
                  ""measures"": [
                    { ""name"": ""Report Margin"", ""expression"": ""DIVIDE([Total Profit], Sales[Amount])"" }
                  ]
                }
              ]
            }";

            var visualB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(visualJson));
            var extB64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(extensionsJson));

            var fabricJson = @"{
              ""definition"": {
                ""parts"": [
                  { ""path"": ""definition/pages/page1/visuals/v1/visual.json"", ""payload"": """ + visualB64 + @""", ""payloadType"": ""InlineBase64"" },
                  { ""path"": ""definition/reportExtensions.json"", ""payload"": """ + extB64 + @""", ""payloadType"": ""InlineBase64"" },
                  { ""path"": ""definition.pbir"", ""payload"": ""e30="", ""payloadType"": ""InlineBase64"" }
                ]
              }
            }";

            var parts = PowerBiWorkspaceService.ParseFabricReportDefinitionJson(fabricJson);
            Assert.AreEqual(3, parts.Count);

            var refs = PbixLayoutParser.ParseFabricDefinitionParts(parts, "re_comercial_ia", "relatorios-dev", out var error);
            Assert.IsNull(error);
            Assert.IsTrue(refs.Any(r => r.TableName == "Customer" && r.ObjectName == "Region" && r.Kind == ReportReferenceKind.Column));
            Assert.IsTrue(refs.Any(r => r.TableName == "Sales" && r.ObjectName == "Total Sales" && r.Kind == ReportReferenceKind.Measure));
            Assert.IsTrue(refs.Any(r => r.ObjectName == "Total Profit"));
            Assert.IsTrue(refs.Any(r => r.TableName == "Sales" && r.ObjectName == "Amount"));
        }

        [TestMethod]
        public void ParseFabricDefinitionPartsSupportsPbirLegacyReportJsonAndRejectsEmptyParts()
        {
            var innerConfig = "{\"singleVisual\":{\"prototypeQuery\":{\"From\":[{\"Name\":\"s\",\"Entity\":\"Sales\"}],\"Select\":[{\"Column\":{\"Expression\":{\"SourceRef\":{\"Source\":\"s\"}},\"Property\":\"OrderDate\"}}]}}}";
            var escapedConfig = innerConfig.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var legacyJson = "{\"sections\":[{\"visualContainers\":[{\"config\":\"" + escapedConfig + "\"}]}]}";

            var legacyParts = new[]
            {
                new PowerBiReportDefinitionPart("report.json", Convert.ToBase64String(Encoding.UTF8.GetBytes(legacyJson)), "InlineBase64")
            };

            var refs = PbixLayoutParser.ParseFabricDefinitionParts(legacyParts, "LegacyRpt", "relatorios-dev", out var error);
            Assert.IsNull(error);
            Assert.IsTrue(refs.Any(r => r.TableName == "Sales" && r.ObjectName == "OrderDate" && r.Kind == ReportReferenceKind.Column));

            var unsupportedOnly = new[]
            {
                new PowerBiReportDefinitionPart("definition.pbir", "e30=", "InlineBase64")
            };
            var emptyRefs = PbixLayoutParser.ParseFabricDefinitionParts(unsupportedOnly, "EmptyRpt", "relatorios-dev", out var emptyError);
            Assert.AreEqual(0, emptyRefs.Count);
            Assert.IsFalse(string.IsNullOrEmpty(emptyError));
        }

        [TestMethod]
        public void DeleteImpactAnalyzerFindsRelationshipsDaxDependentsAndDeletesExtrasInSingleUndo()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;

            var cal = model.AddTable("Calendário");
            var calDate = cal.AddDataColumn("Date");
            var calYear = cal.AddCalculatedColumn("Year", "YEAR('Calendário'[Date])");

            var sales = model.AddTable("Sales");
            var salesDate = sales.AddDataColumn("OrderDate");
            var salesAmount = sales.AddDataColumn("Amount");
            var ytdMeasure = sales.AddMeasure("Sales YTD", "TOTALYTD(SUM(Sales[Amount]), 'Calendário'[Date])");

            var rel = model.AddRelationship();
            rel.FromColumn = salesDate;
            rel.ToColumn = calDate;

            var role = model.AddRole("RecentOnly");
            role.RowLevelSecurity[sales] = "RELATED('Calendário'[Date]) >= DATE(2025, 1, 1)";

            var impacts = DeleteImpactAnalyzer.Analyze(model, new ITabularNamedObject[] { cal });

            // External affected objects: relationship, Sales YTD measure, RecentOnly RLS filter
            Assert.IsTrue(impacts.Any(i => i.ObjectKind == "Relationship" && ReferenceEquals(i.Target, rel)), "Relationship must be reported.");
            Assert.IsTrue(impacts.Any(i => i.ObjectKind == "Measure" && ReferenceEquals(i.Target, ytdMeasure) && i.CanDelete), "Dependent measure must be reported and deletable.");
            var rlsImpact = impacts.FirstOrDefault(i => i.ObjectKind == "RLS Filter");
            Assert.IsNotNull(rlsImpact, "RLS filter must be reported.");
            Assert.IsTrue(rlsImpact.CanDelete, "RLS TablePermission must be selectable for deletion (removes permission without deleting the role).");
            // Child column of Calendário itself must NOT be reported as external impact
            Assert.IsFalse(impacts.Any(i => ReferenceEquals(i.Target, calYear)), "Owned child column should not be reported as external affected object.");

            // Delete Calendário + checked dependent measure + checked RLS TablePermission in a single undoable transaction
            DeleteImpactAnalyzer.ExecuteDeleteWithExtras(handler, new ITabularNamedObject[] { cal }, new ITabularNamedObject[] { ytdMeasure, rlsImpact.Target }, "delete Calendário");
            Assert.IsFalse(model.Tables.Contains("Calendário"));
            Assert.IsFalse(sales.Measures.Contains("Sales YTD"));
            Assert.IsTrue(model.Roles.Contains("RecentOnly"), "Role itself must remain intact when deleting its TablePermission.");
            Assert.IsTrue(string.IsNullOrEmpty(role.RowLevelSecurity[sales]), "RLS filter on Sales must be cleared.");

            // Single Undo restores table, measure, and RLS filter
            handler.UndoManager.Undo();
            Assert.IsTrue(model.Tables.Contains("Calendário"));
            Assert.IsTrue(sales.Measures.Contains("Sales YTD"));
            Assert.IsFalse(string.IsNullOrEmpty(role.RowLevelSecurity[sales]));
        }

        [TestMethod]
        public void DeleteImpactDetectsUseRelationshipAndFolderHelperResolvesContainers()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;

            var cal = model.AddTable("Date");
            var calDate = cal.AddDataColumn("Date");
            var hier = cal.AddHierarchy("Date Hierarchy");
            var lvl = hier.AddLevel(calDate);

            var sales = model.AddTable("Sales");
            var shipDate = sales.AddDataColumn("ShipDate");
            var amount = sales.AddDataColumn("Amount");

            var inactiveRel = model.AddRelationship();
            inactiveRel.FromColumn = shipDate;
            inactiveRel.ToColumn = calDate;
            inactiveRel.IsActive = false;

            var shipMeasure = sales.AddMeasure("Shipped Sales", "CALCULATE(SUM(Sales[Amount]), USERELATIONSHIP(Sales[ShipDate], 'Date'[Date]))");
            var role = model.AddRole("RegionRole");
            role.RowLevelSecurity[sales] = "Sales[Amount] > 0";
            var tp = role.TablePermissions[sales];

            Assert.AreSame(role, tp.GetContainer(false), "TablePermission container must be its ModelRole.");
            Assert.AreSame(hier, lvl.GetContainer(false), "Level container must be its Hierarchy.");

            var relImpacts = DeleteImpactAnalyzer.Analyze(model, new ITabularNamedObject[] { inactiveRel });
            Assert.IsTrue(relImpacts.Any(i => ReferenceEquals(i.Target, shipMeasure)), "USERELATIONSHIP measure must be detected when deleting its relationship.");

            DeleteImpactAnalyzer.ExecuteDeleteWithExtras(handler, new ITabularNamedObject[] { inactiveRel }, new ITabularNamedObject[] { shipMeasure }, "delete relationship");
            Assert.AreEqual(0, model.Relationships.Count);
            Assert.IsFalse(sales.Measures.Contains("Shipped Sales"));

            handler.UndoManager.Undo();
            Assert.AreEqual(1, model.Relationships.Count);
            Assert.IsTrue(sales.Measures.Contains("Shipped Sales"));
        }

        [TestMethod]
        public void UndoManagerGetPendingChangesListsAcceptedChangesSinceCheckpointAndClearsOnRollback()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var sales = model.AddTable("Sales");
            sales.AddDataColumn("Amount");
            handler.UndoManager.SetCheckpoint();

            Assert.AreEqual(0, handler.UndoManager.GetPendingChanges().Count);

            var m = sales.AddMeasure("Total", "SUM(Sales[Amount])");
            m.FormatString = "#,0.00";

            var pending = handler.UndoManager.GetPendingChanges();
            Assert.AreEqual(1, pending.Count, "Property edits on a newly added measure should collapse into the single Added entry.");
            Assert.AreEqual("Added", pending[0].Operation);
            Assert.IsTrue(pending[0].ObjectName.IndexOf("Total", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.IsTrue((pending[0].NewValue ?? string.Empty).Contains("#,0.00"));

            handler.UndoManager.Rollback(toCheckPoint: true);
            Assert.AreEqual(0, handler.UndoManager.GetPendingChanges().Count);
            Assert.IsFalse(sales.Measures.Contains("Total"));
        }

        [TestMethod]
        public void ParseLayoutAndPbirCapturesPageVisualTypeAndContextLocations()
        {
            // Legacy Report/Layout with same measure used in both Card and Matrix on the same page + a Visual Filter
            var cardCfg = "{\"singleVisual\":{\"visualType\":\"card\",\"prototypeQuery\":{\"From\":[{\"Name\":\"m\",\"Entity\":\"_measures\"}],\"Select\":[{\"Measure\":{\"Expression\":{\"SourceRef\":{\"Source\":\"m\"}},\"Property\":\"Vlr. Frete\"}}]}}}";
            var matrixCfg = "{\"singleVisual\":{\"visualType\":\"pivotTable\",\"prototypeQuery\":{\"From\":[{\"Name\":\"m\",\"Entity\":\"_measures\"}],\"Select\":[{\"Measure\":{\"Expression\":{\"SourceRef\":{\"Source\":\"m\"}},\"Property\":\"Vlr. Frete\"}}]}}}";
            var filterJson = "[{\"expression\":{\"Column\":{\"Expression\":{\"SourceRef\":{\"Entity\":\"Sales\"}},\"Property\":\"Year\"}}}]";
            var escCard = cardCfg.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var escMatrix = matrixCfg.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var escFilter = filterJson.Replace("\\", "\\\\").Replace("\"", "\\\"");

            var layout = "{\"sections\":[{\"displayName\":\"dt - Custo Detalhado\",\"visualContainers\":[{\"config\":\"" + escCard + "\"},{\"config\":\"" + escMatrix + "\",\"filters\":\"" + escFilter + "\"}]}]}";

            var refs = PbixLayoutParser.ParseLayoutJson(layout, "re_logistica", "relatorios-dev");
            var freteRefs = refs.Where(r => r.ObjectName == "Vlr. Frete").ToList();
            Assert.AreEqual(2, freteRefs.Count, "Expected separate entries for Card and Matrix on the same page.");
            Assert.IsTrue(freteRefs.Any(r => r.PageName == "dt - Custo Detalhado" && r.VisualType == "Card" && r.Context == "Visual"));
            Assert.IsTrue(freteRefs.Any(r => r.PageName == "dt - Custo Detalhado" && r.VisualType == "Matrix" && r.Context == "Visual"));
            Assert.IsTrue(refs.Any(r => r.ObjectName == "Year" && r.PageName == "dt - Custo Detalhado" && r.VisualType == "Matrix" && r.Context == "Visual Filter"));

            // Verify ModelUsageAnalyzer propagates UsageLocations onto ModelObjectUsage
            var handler = new TabularModelHandler(1500);
            var mTable = handler.Model.AddTable("_measures");
            var frete = mTable.AddMeasure("Vlr. Frete", "1");
            var analysis = ModelUsageAnalyzer.Analyze(handler.Model, refs);
            var usage = analysis.Items.Single(i => ReferenceEquals(i.Target, frete));
            Assert.AreEqual(UsageStatus.Direct, usage.Status);
            Assert.AreEqual(2, usage.UsageLocations.Count);
            Assert.IsTrue(usage.UsageLocations.Any(l => l.WorkspaceName == "relatorios-dev" && l.ReportName == "re_logistica" && l.PageName == "dt - Custo Detalhado" && l.VisualType == "Card" && l.Context == "Visual"));
            Assert.IsTrue(usage.UsageLocations.Any(l => l.VisualType == "Matrix" && l.Context == "Visual"));

            // Ensure ModelOverviewView constructs cleanly without SplitContainer min-size exceptions
            using (var view = new ModelOverviewView(null, () => handler))
            {
                Assert.IsNotNull(view);
            }
        }
    }

    [TestClass]
    public class ObjectCompareTests
    {
        [TestMethod]
        public void ParseFabricItemsJsonParsesMultipleFabricTypesAndContinuationToken()
        {
            var json = @"{
              ""value"": [
                { ""id"": ""id-1"", ""displayName"": ""ms_estoque"", ""type"": ""SemanticModel"", ""workspaceId"": ""ws-1"" },
                { ""id"": ""id-2"", ""displayName"": ""re_vendas"", ""type"": ""Report"", ""workspaceId"": ""ws-1"" },
                { ""id"": ""id-3"", ""displayName"": ""nb_silver"", ""type"": ""Notebook"", ""workspaceId"": ""ws-1"" },
                { ""id"": ""id-4"", ""displayName"": ""lh_gold"", ""type"": ""Lakehouse"", ""workspaceId"": ""ws-1"" }
              ],
              ""continuationToken"": ""tok-abc""
            }";

            var items = PowerBiWorkspaceService.ParseFabricItemsJson(json, "ws-1", out var nextToken);
            Assert.AreEqual("tok-abc", nextToken);
            Assert.AreEqual(4, items.Count);
            Assert.AreEqual("ms_estoque (SemanticModel)", items[0].ToString());
            Assert.AreEqual("Notebook", items[2].Type);
            Assert.AreEqual("lh_gold", items[3].DisplayName);
        }

        [TestMethod]
        public void CompareDefinitionsDetectsModifiedAddedRemovedAndIdenticalFiles()
        {
            string B64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

            var source = new List<PowerBiReportDefinitionPart>
            {
                new PowerBiReportDefinitionPart("definition/expressions.tmdl", B64("expression Server = \"dev.fabric\"\nexpression Db = \"Gold\"\n"), "InlineBase64"),
                new PowerBiReportDefinitionPart("definition/model.tmdl", B64("model Model\n\tculture: pt-BR\n"), "InlineBase64"),
                new PowerBiReportDefinitionPart("definition/only_source.tmdl", B64("table OnlySource\n"), "InlineBase64"),
                new PowerBiReportDefinitionPart("definition/config.json", B64("{\"env\":\"dev\",\"v\":1}"), "InlineBase64")
            };

            var target = new List<PowerBiReportDefinitionPart>
            {
                new PowerBiReportDefinitionPart("definition/expressions.tmdl", B64("expression Server = \"prod.fabric\"\nexpression Db = \"Gold\"\n"), "InlineBase64"),
                new PowerBiReportDefinitionPart("definition/model.tmdl", B64("model Model\n\tculture: pt-BR\n"), "InlineBase64"),
                new PowerBiReportDefinitionPart("definition/only_target.tmdl", B64("table OnlyTarget\n"), "InlineBase64"),
                new PowerBiReportDefinitionPart("definition/config.json", B64("{\"env\":\"prod\",\"v\":1}"), "InlineBase64")
            };

            var result = TabularEditor.UI.ObjectCompare.ObjectCompareEngine.CompareDefinitions(source, target, TimeSpan.FromSeconds(1.2));

            Assert.AreEqual(2, result.ModifiedCount);
            Assert.AreEqual(1, result.OnlyInSourceCount);
            Assert.AreEqual(1, result.OnlyInTargetCount);
            Assert.AreEqual(1, result.IdenticalCount);

            var exprFile = result.Files.Single(f => f.Path == "definition/expressions.tmdl");
            Assert.AreEqual(TabularEditor.UI.ObjectCompare.FileDiffStatus.Modified, exprFile.Status);
            Assert.AreEqual(1, exprFile.AddedLines);
            Assert.AreEqual(1, exprFile.RemovedLines);
            Assert.IsTrue(exprFile.Lines.Any(l => l.LeftKind == TabularEditor.UI.ObjectCompare.DiffLineKind.Modified && l.RightKind == TabularEditor.UI.ObjectCompare.DiffLineKind.Modified));

            var jsonFile = result.Files.Single(f => f.Path == "definition/config.json");
            Assert.AreEqual(TabularEditor.UI.ObjectCompare.FileDiffStatus.Modified, jsonFile.Status);
            Assert.IsTrue(jsonFile.Lines.Count > 1, "JSON payloads should be pretty-printed into multiple lines for readable diffing.");
        }

        [TestMethod]
        public void CompareDefinitionsExtractsAndComparesEmbeddedSqlScriptsFromPipelineJson()
        {
            string B64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));

            var srcJson = @"{
              ""properties"": {
                ""activities"": [
                  {
                    ""name"": ""Script_silver-InventBatch"",
                    ""type"": ""Script"",
                    ""typeProperties"": {
                      ""scripts"": [
                        {
                          ""type"": ""Query"",
                          ""text"": {
                            ""value"": ""USE SC_Warehouse_Bronze;\r\nSELECT\r\n    IB.ITEMID,\r\n    IB.EXPDATE -- Data\r\nFROM dbo.INVENTBATCH IB"",
                            ""type"": ""Expression""
                          }
                        }
                      ]
                    }
                  },
                  {
                    ""name"": ""ForEach_Tables"",
                    ""type"": ""ForEach"",
                    ""typeProperties"": {
                      ""activities"": [
                        {
                          ""name"": ""Copy_Dim"",
                          ""type"": ""Copy"",
                          ""typeProperties"": {
                            ""source"": { ""sqlReaderQuery"": ""SELECT 1 AS Id"" }
                          }
                        }
                      ]
                    }
                  }
                ]
              }
            }";

            var dstJson = @"{
              ""properties"": {
                ""activities"": [
                  {
                    ""name"": ""Script_silver-InventBatch"",
                    ""type"": ""Script"",
                    ""typeProperties"": {
                      ""scripts"": [
                        {
                          ""type"": ""Query"",
                          ""text"": {
                            ""value"": ""USE SC_Warehouse_Bronze;\r\nSELECT\r\n    IB.ITEMID,\r\n    IB.EXPDATE\r\nFROM dbo.INVENTBATCH IB"",
                            ""type"": ""Expression""
                          }
                        }
                      ]
                    }
                  },
                  {
                    ""name"": ""ForEach_Tables"",
                    ""type"": ""ForEach"",
                    ""typeProperties"": {
                      ""activities"": [
                        {
                          ""name"": ""Copy_Dim"",
                          ""type"": ""Copy"",
                          ""typeProperties"": {
                            ""source"": { ""sqlReaderQuery"": ""SELECT 1 AS Id"" }
                          }
                        }
                      ]
                    }
                  }
                ]
              }
            }";

            var res = TabularEditor.UI.ObjectCompare.ObjectCompareEngine.CompareDefinitions(
                new[] { new PowerBiReportDefinitionPart("pipeline-content.json", B64(srcJson), "InlineBase64") },
                new[] { new PowerBiReportDefinitionPart("pipeline-content.json", B64(dstJson), "InlineBase64") });

            var pipeline = res.Files.Single(f => f.Path == "pipeline-content.json");
            Assert.AreEqual(TabularEditor.UI.ObjectCompare.FileDiffStatus.Modified, pipeline.Status);
            Assert.AreEqual(2, pipeline.Children.Count, "Expected both Script activity and nested Copy sqlReaderQuery to be extracted.");

            var scriptChild = pipeline.Children.Single(c => c.Path == "Script_silver-InventBatch.sql");
            Assert.IsTrue(scriptChild.IsChild);
            Assert.IsTrue(scriptChild.IsSql);
            Assert.AreEqual(TabularEditor.UI.ObjectCompare.FileDiffStatus.Modified, scriptChild.Status);
            Assert.AreEqual(5, scriptChild.Lines.Count, "Extracted SQL should be multi-line formatted.");
            Assert.AreEqual(1, scriptChild.AddedLines);
            Assert.AreEqual(1, scriptChild.RemovedLines);

            var copyChild = pipeline.Children.Single(c => c.Path == "Copy_Dim.sql");
            Assert.AreEqual(TabularEditor.UI.ObjectCompare.FileDiffStatus.Identical, copyChild.Status);
        }

        [TestMethod]
        public void ObjectCompareViewConstructsCleanly()
        {
            using (var view = new TabularEditor.UI.ObjectCompare.ObjectCompareView(null))
            {
                Assert.IsNotNull(view);
            }
        }
    }
}
