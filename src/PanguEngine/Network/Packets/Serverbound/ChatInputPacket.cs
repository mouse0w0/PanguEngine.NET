using PanguEngine.Chat;
using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Packets.Serverbound;

internal sealed record ChatInputPacket(string Text) : ServerboundPacket
{
    public override ServerboundPacketType Type => BuiltinPackets.ChatInput;

    internal override void Write(ref Writer writer) => writer.WriteString(Text);

    internal static ChatInputPacket Read(ref Reader reader) => new(reader.ReadString(ChatMessage.MaxInputBytes));
}
