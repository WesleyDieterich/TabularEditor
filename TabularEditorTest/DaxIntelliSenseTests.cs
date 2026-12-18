using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.TextServices;
using TabularEditor.TOMWrapper;
using TabularEditor.UI;

namespace TabularEditor
{
    [TestClass]
    public class DaxIntelliSenseTests
    {
        [TestMethod]
        public void ExtractLocalSymbolsFindsVarsAndDefineQueryObjectsSkippingCommentsAndStrings()
        {
            var dax = @"
DEFINE
    // VAR IgnoredCommentVar = 1
    MEASURE 'Sales'[Temp Revenue] = ""VAR IgnoredStringVar = 2""
    COLUMN 'Sales'[Temp Flag] = 1
    TABLE TempTable = { 1, 2 }
    FUNCTION MyHelper = (x) => x * 2
EVALUATE
    VAR BaseTotal = SUM(Sales[Amount])
    VAR NetTotal = BaseTotal * 0.9
    RETURN ";

            var symbols = DaxLocalSymbols.Extract(dax, dax.Length, includeQueryDefinitions: true);

            CollectionAssert.AreEqual(new[] { "BaseTotal", "NetTotal" }, symbols.Variables);
            Assert.IsTrue(symbols.QueryMeasures.Any(m => m.TableName == "Sales" && m.MeasureName == "Temp Revenue"));
            Assert.IsTrue(symbols.QueryColumns.Any(c => c.TableName == "Sales" && c.ColumnName == "Temp Flag"));
            Assert.IsTrue(symbols.QueryTables.Contains("TempTable"));
            Assert.IsTrue(symbols.QueryFunctions.Contains("MyHelper"));
        }

        [TestMethod]
        public void BuildCompletionsSupportsAccentInsensitiveWordRankingVarsKeywordsAndRejectsBadTable()
        {
            var handler = new TabularModelHandler(1500);
            var model = handler.Model;
            var cal = model.AddTable("Calendário");
            cal.AddDataColumn("Data");
            var sales = model.AddTable("Sales");
            sales.AddDataColumn("Amount");
            sales.AddMeasure("Peso Receita RS", "SUM(Sales[Amount])");

            // 1. Accent-insensitive match: "calendario" -> Calendário
            var dax1 = "SUMX(calendario";
            var ctx1 = DaxCaretContext.Analyze(dax1, dax1.Length, useSemicolons: false);
            var items1 = DaxIntelliSense.BuildCompletions(dax1, dax1.Length, ctx1, model, queryEditor: false, isDark: true);
            Assert.IsTrue(items1.Any(i => i.DisplayText.Contains("Calendário") && i.KindTag == "Tbl"));

            // 2. Word-boundary contains match: "receita" -> [Peso Receita RS]
            var dax2 = "DIVIDE(receita";
            var ctx2 = DaxCaretContext.Analyze(dax2, dax2.Length, useSemicolons: false);
            var items2 = DaxIntelliSense.BuildCompletions(dax2, dax2.Length, ctx2, model, queryEditor: false, isDark: true);
            Assert.IsTrue(items2.Any(i => i.DisplayText == "[Peso Receita RS]" && i.KindTag == "Msr"));

            // 3. Local VAR + Expression Editor keywords (VAR / RETURN)
            var dax3 = "VAR TotalRev = 10\r\nRETURN tot";
            var ctx3 = DaxCaretContext.Analyze(dax3, dax3.Length, useSemicolons: false);
            var items3 = DaxIntelliSense.BuildCompletions(dax3, dax3.Length, ctx3, model, queryEditor: false, isDark: true);
            Assert.AreEqual("TotalRev", items3.First().DisplayText);
            Assert.AreEqual("VAR", items3.First().KindTag);

            var daxKw = "RET";
            var ctxKw = DaxCaretContext.Analyze(daxKw, daxKw.Length, useSemicolons: false);
            var itemsKw = DaxIntelliSense.BuildCompletions(daxKw, daxKw.Length, ctxKw, model, queryEditor: false, isDark: true);
            Assert.IsTrue(itemsKw.Any(i => i.DisplayText == "RETURN" && i.KindTag == "Kw"));

            // 4. Unknown qualifying table 'BadTable'[ must NOT dump other tables' columns
            var daxBad = "'BadTable'[";
            var ctxBad = DaxCaretContext.Analyze(daxBad, daxBad.Length, useSemicolons: false);
            var itemsBad = DaxIntelliSense.BuildCompletions(daxBad, daxBad.Length, ctxBad, model, queryEditor: false, isDark: true);
            Assert.AreEqual(0, itemsBad.Count, "Unknown qualifying table must not suggest columns from other tables.");

            // 5. Valid qualifying table 'Sales'[ returns [Amount] without repeating 'Sales'
            var daxGood = "'Sales'[";
            var ctxGood = DaxCaretContext.Analyze(daxGood, daxGood.Length, useSemicolons: false);
            var itemsGood = DaxIntelliSense.BuildCompletions(daxGood, daxGood.Length, ctxGood, model, queryEditor: false, isDark: true);
            Assert.IsTrue(itemsGood.Any(i => i.InsertText == "[Amount]" && i.KindTag == "Col"));
        }

        [TestMethod]
        public void ResolveHoverTargetHandlesAccentedQualifiedColumnMeasureFunctionAndVar()
        {
            var dax = "VAR MeuValor = CALCULATE([Peso Receita RS], 'Calendário'[Data])";

            var fnPos = dax.IndexOf("CALCULATE") + 2;
            var fnTarget = DaxLocalSymbols.ResolveHoverTarget(dax, fnPos);
            Assert.AreEqual(DaxHoverTargetKind.FunctionCall, fnTarget.Kind);
            Assert.AreEqual("CALCULATE", fnTarget.Name);

            var msrPos = dax.IndexOf("Peso Receita RS") + 3;
            var msrTarget = DaxLocalSymbols.ResolveHoverTarget(dax, msrPos);
            Assert.AreEqual(DaxHoverTargetKind.UnqualifiedMember, msrTarget.Kind);
            Assert.AreEqual("Peso Receita RS", msrTarget.Name);

            var colPos = dax.IndexOf("[Data]") + 2;
            var colTarget = DaxLocalSymbols.ResolveHoverTarget(dax, colPos);
            Assert.AreEqual(DaxHoverTargetKind.QualifiedMember, colTarget.Kind);
            Assert.AreEqual("Calendário", colTarget.TableName);
            Assert.AreEqual("Data", colTarget.Name);

            var varPos = dax.IndexOf("MeuValor") + 2;
            var varTarget = DaxLocalSymbols.ResolveHoverTarget(dax, varPos);
            Assert.AreEqual(DaxHoverTargetKind.Identifier, varTarget.Kind);
            Assert.AreEqual("MeuValor", varTarget.Name);
        }

        [TestMethod]
        public void ParameterHelpAdvancesActiveArgumentIndex()
        {
            var dax = "CALCULATE([Total], Sales[Year] = 2026, ";
            var ctx = DaxCaretContext.Analyze(dax, dax.Length, useSemicolons: false);
            var call = ctx.Calls.First();
            Assert.AreEqual("CALCULATE", call.Name);
            Assert.AreEqual(2, call.Argument);

            var help = DaxFunctionCatalog.Functions.Value["CALCULATE"].GetHelp(call.Argument, useSemicolons: false);
            Assert.IsTrue(help.Contains("Parameter 3:"), "Expected active parameter 3 in help text, got: " + help);
        }
    }
}
