using Microsoft.ML;
using Microsoft.ML.Data;

namespace AlgoTrader.Ensemble.ML;

internal static class LightGbmMetaNative
{
    public static IDataView Data(MLContext context, IEnumerable<LightGbmMetaNativeInput> inputs, int width)
    {
        var schema = SchemaDefinition.Create(typeof(LightGbmMetaNativeInput));
        schema[nameof(LightGbmMetaNativeInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, width);
        return context.Data.LoadFromEnumerable(inputs, schema);
    }
}
