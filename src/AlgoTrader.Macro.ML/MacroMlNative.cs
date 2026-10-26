using Microsoft.ML.Data;
using Microsoft.ML;

namespace AlgoTrader.Macro.ML;

internal static class MacroMlNative
{
    public static IDataView Data(MLContext context, IEnumerable<MacroMlNativeInput> inputs, int width)
    {
        var schema = SchemaDefinition.Create(typeof(MacroMlNativeInput));
        schema[nameof(MacroMlNativeInput.Features)].ColumnType = new VectorDataViewType(NumberDataViewType.Single, width);
        return context.Data.LoadFromEnumerable(inputs, schema);
    }
}
