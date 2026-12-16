using System;
using System.Collections.Generic;
using System.Linq;
using TabularEditor.TextServices;
using TabularEditor.UIServices;

namespace TabularEditor.Dax
{
    public class DaxFormatterError
    {
        public int line;
        public int column;
        public string message;
    }

    public class DaxFormatterResult
    {
        public string FormattedDax;
        public List<DaxFormatterError> errors = new List<DaxFormatterError>();
    }

    /// <summary>
    /// Offline DAX formatter proxy powered by <see cref="LocalDaxFormatter"/>.
    /// No external web API or network requests are used.
    /// </summary>
    public class DaxFormatterProxy : IDaxFormatterProxy
    {
        public static DaxFormatterProxy Instance = new DaxFormatterProxy();

        private DaxFormatterProxy() { }

        public DaxFormatterResult FormatDax(string query, bool useSemicolonsAsSeparators, bool shortFormat, bool skipSpaceAfterFunctionName)
        {
            if (string.IsNullOrWhiteSpace(query))
                return new DaxFormatterResult { FormattedDax = query ?? string.Empty };

            // Support legacy "x :=" wrapper used by ScriptHelper.PrepareForDaxFormatter
            if (query.StartsWith("x :=", StringComparison.Ordinal))
            {
                var body = query.Substring(4);
                var formattedBody = LocalDaxFormatter.Format(body, useSemicolonsAsSeparators, shortFormat, skipSpaceAfterFunctionName);
                return new DaxFormatterResult
                {
                    FormattedDax = "x :=\r\n" + formattedBody
                };
            }

            return new DaxFormatterResult
            {
                FormattedDax = LocalDaxFormatter.Format(query, useSemicolonsAsSeparators, shortFormat, skipSpaceAfterFunctionName)
            };
        }

        public List<DaxFormatterResult> FormatDaxMulti(List<string> dax, bool useSemicolonsAsSeparators, bool shortFormat, bool skipSpaceAfterFunctionName)
        {
            if (dax == null) return new List<DaxFormatterResult>();
            return dax.Select(item => FormatDax(item, useSemicolonsAsSeparators, shortFormat, skipSpaceAfterFunctionName)).ToList();
        }
    }
}
