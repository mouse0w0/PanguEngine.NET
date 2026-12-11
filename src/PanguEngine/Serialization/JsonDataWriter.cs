using System.Text.Json;

namespace PanguEngine.Serialization;

/// <summary>Writes codec values to an existing JSON writer.</summary>
/// <param name="writer">The JSON writer that the caller flushes and disposes.</param>
public readonly struct JsonDataWriter(Utf8JsonWriter writer) : IDataWriter
{
    public void WriteBoolean(bool value) => writer.WriteBooleanValue(value);

    public void WriteInt32(int value) => writer.WriteNumberValue(value);

    public void WriteInt64(long value) => writer.WriteNumberValue(value);

    public void WriteUInt64(ulong value) => writer.WriteNumberValue(value);

    public void WriteSingle(float value) => writer.WriteNumberValue(value);

    public void WriteDouble(double value) => writer.WriteNumberValue(value);

    public void WriteString(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStringValue(value);
    }

    public void WriteBytes(scoped ReadOnlySpan<byte> value) => writer.WriteBase64StringValue(value);

    public void WriteNull() => writer.WriteNullValue();

    public void BeginArray(int count) => writer.WriteStartArray();

    public void EndArray() => writer.WriteEndArray();

    public void BeginMap(int count) => writer.WriteStartObject();

    public void WriteKey(string key) => writer.WritePropertyName(key);

    public void EndMap() => writer.WriteEndObject();
}
