using PanguEngine.Registries;
using PanguEngine.Serialization;

namespace PanguEngine.World.Blocks;

internal sealed class BlockStateCodec : Codec<BlockState>
{
    private static readonly Codec<Dictionary<string, string>> PropertiesCodec = Codecs.MapOf(Codecs.String);

    public override void Encode<TWriter>(ref TWriter writer, BlockState value)
    {
        var definition = value.Block.StateDefinition;
        writer.BeginMap(2);
        writer.WriteKey("block");
        ResourceKey.Codec.Encode(ref writer, BuiltinRegistries.Block.GetKey(value.Block));
        writer.WriteKey("properties");
        writer.BeginMap(definition.Properties.Count);
        for (var index = 0; index < definition.Properties.Count; index++)
        {
            var property = definition.Properties[index];
            var valueIndex = value.StateIndex / definition.Strides[index] % property.ValueCount;
            writer.WriteKey(property.Name);
            writer.WriteString(property.GetValueString(valueIndex));
        }
        writer.EndMap();
        writer.EndMap();
    }

    public override BlockState Decode<TReader>(ref TReader reader)
    {
        ResourceKey? blockKey = null;
        Dictionary<string, string>? properties = null;
        var count = reader.BeginMap();
        for (var index = 0; reader.HasMapEntry(count, index); index++)
        {
            var field = reader.ReadKey();
            try
            {
                switch (field)
                {
                    case "block":
                        if (blockKey is not null)
                            throw new DataFormatException("Duplicate field 'block'.");
                        blockKey = DecodeErrors.Read(ResourceKey.Codec, ref reader);
                        break;
                    case "properties":
                        if (properties is not null)
                            throw new DataFormatException("Duplicate field 'properties'.");
                        properties = DecodeErrors.Read(PropertiesCodec, ref reader);
                        break;
                    default:
                        throw new DataFormatException($"Unknown field '{field}'.");
                }
            }
            catch (DataFormatException exception)
            {
                throw exception.AtField(field);
            }
        }
        reader.EndMap();

        if (blockKey is null)
            throw new DataFormatException("Missing required field 'block'.").AtField("block");
        if (properties is null)
            throw new DataFormatException("Missing required field 'properties'.").AtField("properties");

        return Resolve(blockKey, properties);
    }

    private static BlockState Resolve(ResourceKey blockKey, Dictionary<string, string> properties)
    {
        if (!BuiltinRegistries.Block.TryGet(blockKey, out var block))
            throw new DataFormatException($"Block '{blockKey}' is not registered.").AtField("block");

        var definition = block.StateDefinition;
        var stateIndex = 0;
        foreach (var (name, value) in properties)
        {
            var propertyIndex = definition.GetPropertyIndex(name);
            if (propertyIndex < 0)
                throw new DataFormatException($"Block '{blockKey}' has no property '{name}'.")
                    .AtField(name).AtField("properties");

            var property = definition.Properties[propertyIndex];
            var valueIndex = property.GetValueIndex(value);
            if (valueIndex < 0)
                throw new DataFormatException($"Property '{name}' of block '{blockKey}' has no value '{value}'.")
                    .AtField(name).AtField("properties");

            stateIndex += valueIndex * definition.Strides[propertyIndex];
        }

        if (properties.Count != definition.Properties.Count)
        {
            foreach (var property in definition.Properties)
            {
                if (!properties.ContainsKey(property.Name))
                    throw new DataFormatException($"Property '{property.Name}' of block '{blockKey}' is missing.")
                        .AtField(property.Name).AtField("properties");
            }
        }

        return definition.States[stateIndex];
    }
}
