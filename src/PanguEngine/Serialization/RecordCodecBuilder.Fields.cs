namespace PanguEngine.Serialization;

public sealed partial class RecordCodecBuilder<TRecord>
{
    /// <summary>Defines a record codec with one field.</summary>
    public sealed class Fields<T1>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T> RequiredField<T>(string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T> OptionalField<T>(string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives the declared field value.</summary>
        public Codec<TRecord> Build(Func<T1, TRecord> factory)
            => BuildCodec(_field, values => factory((T1)values[0]!));
    }

    /// <summary>Defines a record codec with two fields.</summary>
    public sealed class Fields<T1, T2>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T> RequiredField<T>(string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T> OptionalField<T>(string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, TRecord> factory)
            => BuildCodec(_field, values => factory((T1)values[0]!, (T2)values[1]!));
    }

    /// <summary>Defines a record codec with three fields.</summary>
    public sealed class Fields<T1, T2, T3>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T> RequiredField<T>(string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T> OptionalField<T>(string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, TRecord> factory)
            => BuildCodec(_field, values => factory((T1)values[0]!, (T2)values[1]!, (T3)values[2]!));
    }

    /// <summary>Defines a record codec with four fields.</summary>
    public sealed class Fields<T1, T2, T3, T4>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T> RequiredField<T>(string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, TRecord> factory)
            => BuildCodec(_field, values => factory((T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!));
    }

    /// <summary>Defines a record codec with five fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T> RequiredField<T>(string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!, (T5)values[4]!));
    }

    /// <summary>Defines a record codec with six fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!, (T5)values[4]!, (T6)values[5]!));
    }

    /// <summary>Defines a record codec with seven fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!));
    }

    /// <summary>Defines a record codec with eight fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, T8, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!, (T8)values[7]!));
    }

    /// <summary>Defines a record codec with nine fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!, (T8)values[7]!, (T9)values[8]!));
    }

    /// <summary>Defines a record codec with ten fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!, (T5)values[4]!,
                (T6)values[5]!, (T7)values[6]!, (T8)values[7]!, (T9)values[8]!, (T10)values[9]!));
    }

    /// <summary>Defines a record codec with eleven fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!, (T8)values[7]!,
                (T9)values[8]!, (T10)values[9]!, (T11)values[10]!));
    }

    /// <summary>Defines a record codec with twelve fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!, (T8)values[7]!,
                (T9)values[8]!, (T10)values[9]!, (T11)values[10]!, (T12)values[11]!));
    }

    /// <summary>Defines a record codec with thirteen fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!, (T8)values[7]!,
                (T9)values[8]!, (T10)values[9]!, (T11)values[10]!, (T12)values[11]!, (T13)values[12]!));
    }

    /// <summary>Defines a record codec with fourteen fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(
            Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!, (T5)values[4]!,
                (T6)values[5]!, (T7)values[6]!, (T8)values[7]!, (T9)values[8]!, (T10)values[9]!,
                (T11)values[10]!, (T12)values[11]!, (T13)values[12]!, (T14)values[13]!));
    }

    /// <summary>Defines a record codec with fifteen fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Appends a required field to the definition.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T> RequiredField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter)
            => new(new Field<T>(_field, name, codec, getter, true, default!));

        /// <summary>Appends a field with a default for missing input.</summary>
        public Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T> OptionalField<T>(
            string name, Codec<T> codec, Func<TRecord, T> getter, T defaultValue)
            => new(new Field<T>(_field, name, codec, getter, false, defaultValue));

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(
            Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!, (T5)values[4]!,
                (T6)values[5]!, (T7)values[6]!, (T8)values[7]!, (T9)values[8]!, (T10)values[9]!,
                (T11)values[10]!, (T12)values[11]!, (T13)values[12]!, (T14)values[13]!, (T15)values[14]!));
    }

    /// <summary>Defines a record codec with sixteen fields.</summary>
    public sealed class Fields<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16>
    {
        private readonly Field _field;

        internal Fields(Field field) => _field = field;

        /// <summary>Builds a codec whose factory receives field values in declaration order.</summary>
        public Codec<TRecord> Build(
            Func<T1, T2, T3, T4, T5, T6, T7, T8, T9, T10, T11, T12, T13, T14, T15, T16, TRecord> factory)
            => BuildCodec(_field, values => factory(
                (T1)values[0]!, (T2)values[1]!, (T3)values[2]!, (T4)values[3]!,
                (T5)values[4]!, (T6)values[5]!, (T7)values[6]!, (T8)values[7]!,
                (T9)values[8]!, (T10)values[9]!, (T11)values[10]!, (T12)values[11]!,
                (T13)values[12]!, (T14)values[13]!, (T15)values[14]!, (T16)values[15]!));
    }
}
