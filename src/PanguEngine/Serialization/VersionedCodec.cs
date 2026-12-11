namespace PanguEngine.Serialization;

/// <summary>Adds versioning and migrations to a codec.</summary>
public sealed class VersionedCodec<T> : Codec<T>
{
    private readonly IReadOnlyDictionary<int, Func<DataValue, DataValue>>? _migrations;

    /// <summary>Defines the current version, its codec, and migrations keyed by the version each step upgrades.</summary>
    /// <remarks>The migration table must remain unchanged after it is passed to the codec.</remarks>
    public VersionedCodec(int currentVersion, Codec<T> codec,
        IReadOnlyDictionary<int, Func<DataValue, DataValue>>? migrations = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(currentVersion);
        if (migrations is not null)
        {
            foreach (var version in migrations.Keys)
            {
                if (version <= 0 || version >= currentVersion)
                    throw new ArgumentException($"Version {version} must be positive and older than version {currentVersion}.",
                        nameof(migrations));
            }
        }

        CurrentVersion = currentVersion;
        ValueCodec = codec;
        _migrations = migrations;
    }

    /// <summary>The data version written by this codec.</summary>
    public int CurrentVersion { get; }

    /// <summary>The codec for values in the current version.</summary>
    public Codec<T> ValueCodec { get; }

    public override void Encode<TWriter>(ref TWriter writer, T value)
    {
        writer.BeginArray(2);
        writer.WriteInt32(CurrentVersion);
        ValueCodec.Encode(ref writer, value);
        writer.EndArray();
    }

    public override T Decode<TReader>(ref TReader reader)
    {
        var version = ReadVersion(ref reader);
        try
        {
            if (version == CurrentVersion)
            {
                var value = DecodeErrors.Read(ValueCodec, ref reader);
                reader.EndArray();
                return value;
            }
            if (version <= 0 || version > CurrentVersion)
                throw new DataFormatException("The version is not supported.");

            return ReadHistoricalValue(version, ref reader);
        }
        catch (DataFormatException exception)
        {
            throw exception.WithContext($"Cannot read record version {version}");
        }
        catch (Exception exception) when (DecodeErrors.IsInputError(exception))
        {
            throw new DataFormatException($"Cannot read record version {version}: {exception.Message}", exception);
        }
    }

    private static int ReadVersion<TReader>(ref TReader reader) where TReader : IDataReader, allows ref struct
    {
        try
        {
            if (reader.BeginArray() is { } count && count != 2)
                throw new DataFormatException("A versioned record must contain a version and a value.");

            return reader.ReadInt32();
        }
        catch (DataFormatException exception)
        {
            throw exception.WithContext("Cannot read the versioned record header");
        }
        catch (Exception exception) when (DecodeErrors.IsInputError(exception))
        {
            throw new DataFormatException($"Cannot read the versioned record header: {exception.Message}", exception);
        }
    }

    private T ReadHistoricalValue<TReader>(int version, ref TReader reader)
        where TReader : IDataReader, allows ref struct
    {
        var migrations = _migrations ?? throw new DataFormatException("No migration is registered.");
        for (var step = version; step < CurrentVersion; step++)
        {
            if (!migrations.ContainsKey(step))
                throw new DataFormatException($"No migration is registered from version {step} to {step + 1}.");
        }

        var payloadDepth = reader.ContainerDepth;
        var value = DataValueDecoder.Read(ref reader);
        reader.EndArray();
        if (reader.ContainerDepth == 0)
            reader.EnsureEnd();
        for (var step = version; step < CurrentVersion; step++)
        {
            try
            {
                value = migrations[step](value);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not OperationCanceledException)
            {
                throw new DataFormatException($"Migration from version {step} to {step + 1} failed.", exception);
            }
        }

        var migrated = new DataValueReader(value, payloadDepth);
        var result = DecodeErrors.Read(ValueCodec, ref migrated);
        migrated.EnsureEnd();
        return result;
    }
}
