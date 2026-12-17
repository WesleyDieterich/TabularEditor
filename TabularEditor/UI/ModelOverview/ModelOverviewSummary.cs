using System;
using System.Collections.Generic;
using System.Linq;
using TabularEditor.TOMWrapper;
using TabularEditor.UIServices;

namespace TabularEditor.UI.ModelOverview
{
    internal sealed class ModelDataSourceInfo
    {
        public string Name { get; }
        public string Kind { get; }
        public string Origin { get; }
        public string Details { get; }

        public ModelDataSourceInfo(string name, string kind, string origin, string details)
        {
            Name = name ?? string.Empty;
            Kind = kind ?? string.Empty;
            Origin = origin ?? string.Empty;
            Details = details ?? string.Empty;
        }
    }

    internal sealed class ModelOverviewSummary
    {
        public string ModelName { get; }
        public int TableCount { get; }
        public int ColumnCount { get; }
        public int MeasureCount { get; }
        public int RelationshipCount { get; }
        public int CalculationGroupCount { get; }
        public int SharedExpressionCount { get; }
        public int RoleCount { get; }
        public int PartitionCount { get; }
        public List<ModelDataSourceInfo> DataSources { get; }

        private ModelOverviewSummary(
            string modelName,
            int tableCount,
            int columnCount,
            int measureCount,
            int relationshipCount,
            int calculationGroupCount,
            int sharedExpressionCount,
            int roleCount,
            int partitionCount,
            List<ModelDataSourceInfo> dataSources)
        {
            ModelName = modelName ?? string.Empty;
            TableCount = tableCount;
            ColumnCount = columnCount;
            MeasureCount = measureCount;
            RelationshipCount = relationshipCount;
            CalculationGroupCount = calculationGroupCount;
            SharedExpressionCount = sharedExpressionCount;
            RoleCount = roleCount;
            PartitionCount = partitionCount;
            DataSources = dataSources ?? new List<ModelDataSourceInfo>();
        }

        public static ModelOverviewSummary FromModel(Model model, string displayNameOverride = null)
        {
            if (model == null)
                return null;

            var tables = model.Tables.ToList();
            var calcGroups = tables.OfType<CalculationGroupTable>().Count();
            var columns = model.AllColumns.Count();
            var measures = model.AllMeasures.Count();
            var relationships = model.Relationships.Count;
            var expressions = model.Expressions.Count;
            var roles = model.Roles.Count;
            var partitions = model.AllPartitions.Count();

            var sources = ExtractTomDataSources(model);

            return new ModelOverviewSummary(
                modelName: !string.IsNullOrWhiteSpace(displayNameOverride)
                    ? displayNameOverride
                    : (model.Database?.Name ?? model.Name ?? "Model"),
                tableCount: tables.Count,
                columnCount: columns,
                measureCount: measures,
                relationshipCount: relationships,
                calculationGroupCount: calcGroups,
                sharedExpressionCount: expressions,
                roleCount: roles,
                partitionCount: partitions,
                dataSources: sources);
        }

        public ModelOverviewSummary WithServiceDatasources(IEnumerable<PowerBiDatasetDatasource> serviceDatasources)
        {
            var merged = new List<ModelDataSourceInfo>(DataSources);
            if (serviceDatasources != null)
            {
                var seen = new HashSet<string>(
                    merged.Select(d => $"{d.Kind}|{d.Details}"),
                    StringComparer.OrdinalIgnoreCase);

                foreach (var ds in serviceDatasources)
                {
                    if (ds == null) continue;
                    var details = ds.DisplayConnection;
                    var kind = string.IsNullOrWhiteSpace(ds.DatasourceType) ? "Power BI Data Source" : ds.DatasourceType;
                    var key = $"{kind}|{details}";
                    if (!seen.Add(key)) continue;

                    var name = !string.IsNullOrWhiteSpace(ds.Name)
                        ? ds.Name
                        : (!string.IsNullOrWhiteSpace(details) ? details : kind);
                    merged.Add(new ModelDataSourceInfo(name, kind, "Power BI Service", details));
                }
            }

            return new ModelOverviewSummary(
                ModelName,
                TableCount,
                ColumnCount,
                MeasureCount,
                RelationshipCount,
                CalculationGroupCount,
                SharedExpressionCount,
                RoleCount,
                PartitionCount,
                merged);
        }

        private static List<ModelDataSourceInfo> ExtractTomDataSources(Model model)
        {
            var result = new List<ModelDataSourceInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var ds in model.DataSources)
            {
                string kind;
                string details;
                if (ds is ProviderDataSource pds)
                {
                    kind = string.IsNullOrWhiteSpace(pds.Provider) ? "Provider Data Source" : pds.Provider;
                    details = pds.ConnectionString ?? string.Empty;
                }
                else if (ds is StructuredDataSource sds)
                {
                    kind = string.IsNullOrWhiteSpace(sds.Protocol) ? "Power Query Data Source" : sds.Protocol;
                    details = string.Join(" / ", new[] { sds.Server, sds.Database, sds.Url, sds.Path }
                        .Where(s => !string.IsNullOrWhiteSpace(s)));
                }
                else
                {
                    kind = ds.Type.ToString();
                    details = string.Empty;
                }

                var key = $"ds|{ds.Name}|{details}";
                if (seen.Add(key))
                    result.Add(new ModelDataSourceInfo(ds.Name, kind, "Model Metadata", details));
            }

            var hasDirectLake = model.AllPartitions.OfType<EntityPartition>().Any();
            if (hasDirectLake)
            {
                foreach (var ep in model.AllPartitions.OfType<EntityPartition>())
                {
                    var exprName = ep.ExpressionSource?.Name ?? "Direct Lake";
                    var key = $"dl|{exprName}";
                    if (seen.Add(key))
                        result.Add(new ModelDataSourceInfo(exprName, "Direct Lake", "Model Metadata", ep.ExpressionSource?.Expression ?? string.Empty));
                }
            }

            foreach (var expr in model.Expressions)
            {
                var key = $"expr|{expr.Name}";
                if (!seen.Add(key)) continue;
                var preview = SummarizeExpression(expr.Expression);
                result.Add(new ModelDataSourceInfo(expr.Name, "Shared Expression", "Model Metadata", preview));
            }

            return result;
        }

        private static string SummarizeExpression(string expression)
        {
            if (string.IsNullOrWhiteSpace(expression)) return string.Empty;
            var singleLine = string.Join(" ", expression
                .Replace("\r\n", "\n")
                .Replace('\r', '\n')
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim()));
            return singleLine.Length <= 140 ? singleLine : singleLine.Substring(0, 137) + "...";
        }
    }
}
