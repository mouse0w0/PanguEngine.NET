namespace PanguEngine.Serialization;

internal static class DataValueDecoder
{
    internal static DataValue Read<TReader>(ref TReader reader) where TReader : IDataReader, allows ref struct =>
        reader.TryReadDataValue(out var value) ? value : ReadTree(ref reader);

    private static DataValue ReadTree<TReader>(ref TReader reader) where TReader : IDataReader, allows ref struct
    {
        try
        {
            var kind = reader.PeekValueKind();
            switch (kind)
            {
                case DataValueKind.Null:
                    reader.TryReadNull();
                    return default;
                case DataValueKind.Boolean:
                    return new DataValue(reader.ReadBoolean());
                case DataValueKind.SignedInteger:
                    return new DataValue(reader.ReadInt64());
                case DataValueKind.UnsignedInteger:
                    return new DataValue(reader.ReadUInt64());
                case DataValueKind.Single:
                    return new DataValue(reader.ReadSingle());
                case DataValueKind.Double:
                    return new DataValue(reader.ReadDouble());
                case DataValueKind.NumberLiteral:
                    return DataValue.FromNumberLiteral(reader.ReadNumberLiteral());
                case DataValueKind.String:
                    return new DataValue(reader.ReadString());
                case DataValueKind.Base64Candidate:
                    return DataValue.FromBase64Candidate(reader.ReadString());
                case DataValueKind.Bytes:
                    return new DataValue(reader.ReadBytes());
                case DataValueKind.Array:
                    return ReadArray(ref reader);
                case DataValueKind.Map:
                    return ReadMap(ref reader);
                default:
                    throw new DataFormatException($"Unsupported value kind {kind}.");
            }
        }
        catch (Exception exception) when (DecodeErrors.IsInputError(exception))
        {
            throw new DataFormatException(exception.Message, exception);
        }
    }

    private static DataValue ReadArray<TReader>(ref TReader reader) where TReader : IDataReader, allows ref struct
    {
        var count = reader.BeginArray();
        var items = new List<DataValue>(count.GetValueOrDefault());
        for (var index = 0; ; index++)
        {
            try
            {
                if (!reader.HasArrayElement(count, index))
                    break;

                items.Add(ReadTree(ref reader));
            }
            catch (Exception exception) when (exception is DataFormatException || DecodeErrors.IsInputError(exception))
            {
                var error = exception as DataFormatException ?? new DataFormatException(exception.Message, exception);
                throw error.AtIndex(index);
            }
        }
        reader.EndArray();
        return new DataValue(items);
    }

    private static DataValue ReadMap<TReader>(ref TReader reader) where TReader : IDataReader, allows ref struct
    {
        var count = reader.BeginMap();
        var map = new Dictionary<string, DataValue>(count.GetValueOrDefault(), StringComparer.Ordinal);
        for (var index = 0; reader.HasMapEntry(count, index); index++)
        {
            var key = reader.ReadKey();
            try
            {
                if (map.ContainsKey(key))
                    throw new DataFormatException($"Duplicate key '{key}'.");

                map.Add(key, ReadTree(ref reader));
            }
            catch (DataFormatException exception)
            {
                throw exception.AtField(key);
            }
        }
        reader.EndMap();
        return new DataValue(map);
    }
}
