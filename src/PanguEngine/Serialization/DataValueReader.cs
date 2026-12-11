namespace PanguEngine.Serialization;

internal struct DataValueReader(DataValue root, int containingDepth) : IDataReader
{
    private DataValue _pending = root;
    private bool _hasPending = true;
    private Container _container;
    private Stack<Container>? _parents;

    public int ContainerDepth => containingDepth + (_parents?.Count ?? 0);

    public DataValueKind PeekValueKind() => Peek().Kind;

    public ReadOnlyMemory<byte> ReadNumberLiteral()
    {
        var value = ReadValue();
        return value.Kind == DataValueKind.NumberLiteral
            ? value.NumberLiteral : throw new DataFormatException("Expected a number literal.");
    }

    public bool TryReadDataValue(out DataValue value)
    {
        value = ReadValue();
        return true;
    }

    public bool ReadBoolean() => ReadValue().AsBoolean();

    public int ReadInt32() => checked((int)ReadValue().AsInt64());

    public long ReadInt64() => ReadValue().AsInt64();

    public ulong ReadUInt64() => ReadValue().AsUInt64();

    public float ReadSingle() => ReadValue().AsSingle();

    public double ReadDouble() => ReadValue().AsDouble();

    public string ReadString() => ReadValue().AsString();

    public byte[] ReadBytes() => ReadValue().AsBytes();

    public bool TryReadNull()
    {
        if (Peek().Kind != DataValueKind.Null)
            return false;

        _hasPending = false;
        return true;
    }

    public int? BeginArray()
    {
        var items = ReadValue().AsArray();
        EnterContainer(new Container { Items = items, Count = items.Count });
        return items.Count;
    }

    public bool HasArrayElement(int? count, int index) => index < count.GetValueOrDefault();

    public void EndArray() => EndContainer();

    public int? BeginMap()
    {
        var map = ReadValue().AsMap();
        EnterContainer(new Container { Entries = map.GetEnumerator(), Count = map.Count });
        return map.Count;
    }

    public bool HasMapEntry(int? count, int index) => index < count.GetValueOrDefault();

    public string ReadKey()
    {
        if (_hasPending || _container.Items is not null || _container.Index == _container.Count)
            throw new DataFormatException("Expected a map key.");

        _container.Entries.MoveNext();
        _container.Index++;
        var entry = _container.Entries.Current;
        _pending = entry.Value;
        _hasPending = true;
        return entry.Key;
    }

    public void EndMap() => EndContainer();

    public void EnsureEnd()
    {
        if (_hasPending || _parents is { Count: > 0 })
            throw new DataFormatException("The root value was not read completely.");
    }

    private DataValue Peek()
    {
        if (!_hasPending)
        {
            var items = _container.Items;
            if (items is null || _container.Index == _container.Count)
                throw new DataFormatException("Expected a value.");

            _pending = items[_container.Index++];
            _hasPending = true;
        }

        return _pending;
    }

    private DataValue ReadValue()
    {
        var value = Peek();
        _hasPending = false;
        return value;
    }

    private void EnterContainer(Container container)
    {
        if (ContainerDepth == SerializationDefaults.MaxContainerDepth)
            throw new DataFormatException($"The maximum container depth is {SerializationDefaults.MaxContainerDepth}.");

        (_parents ??= new Stack<Container>()).Push(_container);
        _container = container;
    }

    private void EndContainer()
    {
        if (_parents is not { Count: > 0 } || _hasPending || _container.Index != _container.Count)
            throw new DataFormatException("The container was not read completely.");

        _container = _parents.Pop();
    }

    private struct Container
    {
        internal List<DataValue>? Items;
        internal Dictionary<string, DataValue>.Enumerator Entries;
        internal int Count;
        internal int Index;
    }
}
