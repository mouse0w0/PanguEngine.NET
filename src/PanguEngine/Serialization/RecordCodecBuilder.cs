namespace PanguEngine.Serialization;

/// <summary>Begins a record codec definition by declaring its first field.</summary>
public sealed partial class RecordCodecBuilder<TRecord>
{
    internal RecordCodecBuilder()
    {
    }

    /// <summary>Declares a field that every input record must contain.</summary>
    public Fields<TField> RequiredField<TField>(
        string name, Codec<TField> codec, Func<TRecord, TField> getter)
        => new(new Field<TField>(null, name, codec, getter, true, default!));

    /// <summary>Declares a field that uses the specified default when absent from input.</summary>
    public Fields<TField> OptionalField<TField>(
        string name, Codec<TField> codec, Func<TRecord, TField> getter, TField defaultValue)
        => new(new Field<TField>(null, name, codec, getter, false, defaultValue));

    private static Codec<TRecord> BuildCodec(Field lastField, Func<object?[], TRecord> factory)
    {
        var fields = new Field[lastField.Index + 1];
        for (var field = lastField; field is not null; field = field.Previous)
            fields[field.Index] = field;

        return new RecordCodec(fields, factory);
    }

    private sealed class RecordCodec(Field[] fields, Func<object?[], TRecord> factory) : Codec<TRecord>
    {
        private readonly Dictionary<string, Field> _fieldsByName =
            fields.ToDictionary(static field => field.Name, StringComparer.Ordinal);

        public override void Encode<TWriter>(ref TWriter writer, TRecord value)
        {
            writer.BeginMap(fields.Length);
            foreach (var field in fields)
            {
                writer.WriteKey(field.Name);
                field.Encode(ref writer, value);
            }
            writer.EndMap();
        }

        public override TRecord Decode<TReader>(ref TReader reader)
        {
            var count = reader.BeginMap();
            var values = new object?[fields.Length];
            var seen = new bool[fields.Length];
            for (var index = 0; reader.HasMapEntry(count, index); index++)
            {
                var name = reader.ReadKey();
                if (!_fieldsByName.TryGetValue(name, out var field))
                    throw new DataFormatException($"Unknown field '{name}'.").AtField(name);
                if (seen[field.Index])
                    throw new DataFormatException($"Duplicate field '{name}'.").AtField(name);

                try
                {
                    values[field.Index] = field.Decode(ref reader);
                }
                catch (DataFormatException exception)
                {
                    throw exception.AtField(name);
                }
                seen[field.Index] = true;
            }
            reader.EndMap();

            foreach (var field in fields)
            {
                if (seen[field.Index])
                    continue;
                if (field.IsRequired)
                    throw new DataFormatException($"Missing required field '{field.Name}'.").AtField(field.Name);

                values[field.Index] = field.DefaultValue;
            }

            return factory(values);
        }
    }

    internal abstract class Field
    {
        protected Field(Field? previous, string name, bool required)
        {
            for (var field = previous; field is not null; field = field.Previous)
            {
                if (string.Equals(field.Name, name, StringComparison.Ordinal))
                    throw new ArgumentException($"Field '{name}' is already declared.", nameof(name));
            }

            Previous = previous;
            Index = previous is null ? 0 : previous.Index + 1;
            Name = name;
            IsRequired = required;
        }

        internal Field? Previous { get; }
        internal int Index { get; }
        internal string Name { get; }
        internal bool IsRequired { get; }
        internal abstract object? DefaultValue { get; }

        internal abstract void Encode<TWriter>(ref TWriter writer, TRecord record)
            where TWriter : IDataWriter, allows ref struct;

        internal abstract object? Decode<TReader>(ref TReader reader)
            where TReader : IDataReader, allows ref struct;
    }

    private sealed class Field<TField>(Field? previous, string name, Codec<TField> codec, Func<TRecord, TField> getter,
        bool required, TField defaultValue) : Field(previous, name, required)
    {
        internal override object? DefaultValue => defaultValue;

        internal override void Encode<TWriter>(ref TWriter writer, TRecord record)
            => codec.Encode(ref writer, getter(record));

        internal override object? Decode<TReader>(ref TReader reader) => DecodeErrors.Read(codec, ref reader);
    }
}
