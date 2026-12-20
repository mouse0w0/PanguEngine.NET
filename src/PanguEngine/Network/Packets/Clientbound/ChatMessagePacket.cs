using PanguEngine.Chat;
using PanguEngine.Network.Serialization;
using PanguEngine.Registries;

namespace PanguEngine.Network.Packets.Clientbound;

internal sealed record ChatMessagePacket(ChatMessage Message) : ClientboundPacket
{
    public override ClientboundPacketType Type => BuiltinPackets.ChatMessage;

    internal override void Write(ref Writer writer)
    {
        writer.WriteCount(BuiltinIdTables.MessageCategory.GetId(Message.Category));
        writer.WriteString(Message.Text);
    }

    internal static ChatMessagePacket Read(ref Reader reader)
    {
        var categoryId = reader.ReadVarUInt32();
        if (categoryId >= (uint)BuiltinIdTables.MessageCategory.Count)
            throw new InvalidDataException("Unknown message category identifier.");
        var category = BuiltinIdTables.MessageCategory.Get((int)categoryId);
        var text = reader.ReadString(ChatMessage.MaxTextBytes);
        if (!ChatMessage.IsValidText(text, ChatMessage.MaxTextBytes))
            throw new InvalidDataException("Invalid chat message text.");
        return new(new ChatMessage(category, text));
    }
}
