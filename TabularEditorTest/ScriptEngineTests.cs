using System;
using System.Collections.Generic;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace TabularEditor
{
    [TestClass]
    public class ScriptEngineTests
    {
        [TestInitialize]
        public void TestInitialize()
        {
            ScriptEngine.InitScriptEngine(new List<Assembly>());
        }

        [TestMethod]
        public void AddOutputLineNumbersNoArgsMultiline2()
        {
            var original = @"var x = ""test"";
x.Output();
// This is a comment";

            var expected = @"var x = ""test"";
x.Output(2);
// This is a comment";

            Assert.AreEqual(expected, ScriptEngine.AddOutputLineNumbers(original));
        }

        [TestMethod]
        public void AddOutputLineNumbersNoArgsSingleLine()
        {
            var original = "Output();";
            var expected = "Output(1);";
            Assert.AreEqual(expected, ScriptEngine.AddOutputLineNumbers(original));
        }
        [TestMethod]
        public void AddOutputLineNumbersNoArgsMultiline1()
        {
            var original = @"Output(
);";
            var expected = @"Output(
1);";
            Assert.AreEqual(expected, ScriptEngine.AddOutputLineNumbers(original));
        }

        [TestMethod]
        public void AddOutputLineNumbersMultiline2()
        {
            var original = @"var x = ""test"";
Output(x);
// This is a comment";

            var expected = @"var x = ""test"";
Output(x,2);
// This is a comment";

            Assert.AreEqual(expected, ScriptEngine.AddOutputLineNumbers(original));
        }

        [TestMethod]
        public void AddOutputLineNumbersSingleLine()
        {
            var original = "Output(\"Test\");";
            var expected = "Output(\"Test\",1);";
            Assert.AreEqual(expected, ScriptEngine.AddOutputLineNumbers(original));
        }
        [TestMethod]
        public void AddOutputLineNumbersMultiline1()
        {
            var original = @"Output(
    ""Test""
);";
            var expected = @"Output(
    ""Test""
,1);";
            Assert.AreEqual(expected, ScriptEngine.AddOutputLineNumbers(original));
        }

        [TestMethod]
        public void ReplaceGlobalMethodCallsNoChange()
        {
            var original = @"var x = ""test"";
x.Output();
// This is a comment";

            var expected = @"var x = ""test"";
x.Output();
// This is a comment";

            Assert.AreEqual(expected, ScriptEngine.ReplaceGlobalMethodCalls(original));
        }

        [TestMethod]
        public void ReplaceGlobalMethodCallsNoArgsSingleLine()
        {
            var original = "Output();";
            var expected = "TabularEditor.Scripting.ScriptHelper.Output();";
            Assert.AreEqual(expected, ScriptEngine.ReplaceGlobalMethodCalls(original));
        }
        [TestMethod]
        public void ReplaceGlobalMethodCallsNoArgsMultiline1()
        {
            var original = @"Output(
);";
            var expected = @"TabularEditor.Scripting.ScriptHelper.Output(
);";
            Assert.AreEqual(expected, ScriptEngine.ReplaceGlobalMethodCalls(original));
        }

        [TestMethod]
        public void ReplaceGlobalMethodCallsMultiline2()
        {
            var original = @"var x = ""test"";
Output(x);
// This is a comment";

            var expected = @"var x = ""test"";
TabularEditor.Scripting.ScriptHelper.Output(x);
// This is a comment";

            Assert.AreEqual(expected, ScriptEngine.ReplaceGlobalMethodCalls(original));
        }

        [TestMethod]
        public void ReplaceGlobalMethodCallsSingleLine()
        {
            var original = "Output(\"Test\");";
            var expected = "TabularEditor.Scripting.ScriptHelper.Output(\"Test\");";
            Assert.AreEqual(expected, ScriptEngine.ReplaceGlobalMethodCalls(original));
        }
        [TestMethod]
        public void ReplaceGlobalMethodCallsMultiline1()
        {
            var original = @"Output(
    ""Test""
);";
            var expected = @"TabularEditor.Scripting.ScriptHelper.Output(
    ""Test""
);";
            Assert.AreEqual(expected, ScriptEngine.ReplaceGlobalMethodCalls(original));
        }

        [TestMethod]
        public void CompileModernCSharpWithRoslyn()
        {
            var script = @"
var items = new List<string> { ""a"", ""b"" };
var label = items?.Count switch { 2 => ""two"", _ => ""other"" };
var interpolated = $""Count={label}"";
if (interpolated != ""Count=two"") throw new Exception(""Unexpected result"");
";
            var action = ScriptEngine.CompileScript(script, out var results);
            Assert.AreEqual(0, results.Errors.Count, results.Errors.Count > 0 ? results.Errors[0].ErrorText : "");
            Assert.IsNotNull(action);
            action(null, null);
        }

        [TestMethod]
        public void TryGetBracketReferenceAtResolvesMeasuresAndRejectsCommentsAndStrings()
        {
            var dax = "CALCULATE([Total Sales], 'Sales Data'[Net Margin], _measures[Margem [BR]]]) // [Ignored]\r\n+ \"[Also Ignored]\"";

            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("Total"), out var t1, out var o1));
            Assert.IsNull(t1);
            Assert.AreEqual("Total Sales", o1);

            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("Net"), out var t2, out var o2));
            Assert.AreEqual("Sales Data", t2);
            Assert.AreEqual("Net Margin", o2);

            // Clicking on the table qualifier part of 'Sales Data'[Net Margin]
            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("Sales Data"), out var t3, out var o3));
            Assert.AreEqual("Sales Data", t3);
            Assert.AreEqual("Net Margin", o3);

            // Escaped ']]' inside measure name
            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("Margem"), out var t4, out var o4));
            Assert.AreEqual("_measures", t4);
            Assert.AreEqual("Margem [BR]", o4);

            // Comment and string must be ignored
            Assert.IsFalse(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("Ignored"), out _, out _));
            Assert.IsFalse(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("Also Ignored"), out _, out _));
        }

        [TestMethod]
        public void TryGetBracketReferenceAtHandlesTrailingBracketEdgeEofAndSpecialTableNames()
        {
            var dax = "DIVIDE([Peso Cancelado], 'f-Notas.2026'[Valor Total])";

            // Clicking right half of ']' before ',' maps to the comma index
            var commaAfterBracket = dax.IndexOf("],") + 1;
            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, commaAfterBracket, out var t1, out var o1));
            Assert.IsNull(t1);
            Assert.AreEqual("Peso Cancelado", o1);

            // Clicking inside quoted table name with '-' and '.'
            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(dax, dax.IndexOf("f-Notas"), out var t2, out var o2));
            Assert.AreEqual("f-Notas.2026", t2);
            Assert.AreEqual("Valor Total", o2);

            // Clicking right edge of ']' at EOF (position == text.Length)
            var eofDax = "SUMX(Sales, [Receita])";
            var justMeasure = "[Receita]";
            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(justMeasure, justMeasure.Length, out var t3, out var o3));
            Assert.IsNull(t3);
            Assert.AreEqual("Receita", o3);
            Assert.IsTrue(TextServices.ExpressionParser.TryGetBracketReferenceAt(eofDax, eofDax.IndexOf("])") + 1, out var t4, out var o4));
            Assert.IsNull(t4);
            Assert.AreEqual("Receita", o4);
        }
    }
}
