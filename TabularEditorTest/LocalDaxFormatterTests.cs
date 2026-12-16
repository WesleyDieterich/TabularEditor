using Microsoft.VisualStudio.TestTools.UnitTesting;
using TabularEditor.Dax;
using TabularEditor.TextServices;

namespace TabularEditor
{
    [TestClass]
    public class LocalDaxFormatterTests
    {
        [TestMethod]
        public void FormatsSimpleFunctionAndUppercasesKeywords()
        {
            var result = LocalDaxFormatter.Format("sum('Sales'[Amount])", useSemicolonsAsSeparators: false, shortFormat: false, skipSpaceAfterFunctionName: false);
            Assert.AreEqual("SUM ( 'Sales'[Amount] )", result);
        }

        [TestMethod]
        public void RespectsSkipSpaceAfterFunctionName()
        {
            var result = LocalDaxFormatter.Format("sum('Sales'[Amount])", useSemicolonsAsSeparators: false, shortFormat: false, skipSpaceAfterFunctionName: true);
            Assert.AreEqual("SUM('Sales'[Amount])", result);
        }

        [TestMethod]
        public void FormatsVarReturnAndMultilineCalculate()
        {
            var input = "var a=calculate(sum('Sales'[Amount]),'Date'[Year]=2025,all('Region'[Country])) return divide(a,[Total])";
            var result = LocalDaxFormatter.Format(input);

            Assert.IsTrue(result.Contains("VAR a = CALCULATE ("), result);
            Assert.IsTrue(result.Contains("RETURN\r\n    DIVIDE ( a, [Total] )"), result);
            Assert.IsTrue(result.Contains("'Date'[Year] = 2025,"), result);
        }

        [TestMethod]
        public void PreservesCommentsAndStrings()
        {
            var input = "// Header comment\nVAR x = \"hello, world\" // inline\nRETURN x";
            var result = LocalDaxFormatter.Format(input);

            Assert.IsTrue(result.Contains("// Header comment"), result);
            Assert.IsTrue(result.Contains("\"hello, world\" // inline"), result);
            Assert.IsTrue(result.Contains("RETURN\r\n    x"), result);
        }

        [TestMethod]
        public void FormatsDaxQueryClauses()
        {
            var input = "define measure 'Sales'[M] = sum('Sales'[Amount]) evaluate summarizecolumns('Date'[Year],\"Sales\",[M])";
            var result = LocalDaxFormatter.Format(input);

            Assert.IsTrue(result.StartsWith("DEFINE\r\n    MEASURE 'Sales'[M] = SUM ( 'Sales'[Amount] )"), result);
            Assert.IsTrue(result.Contains("\r\n\r\nEVALUATE\r\nSUMMARIZECOLUMNS ("), result);
        }

        [TestMethod]
        public void DaxFormatterProxyWorksOffline()
        {
            var res = DaxFormatterProxy.Instance.FormatDax("x :=sum('T'[C])", false, false, true);
            Assert.AreEqual("x :=\r\nSUM('T'[C])", res.FormattedDax);
            Assert.AreEqual(0, res.errors.Count);
        }
    }
}
