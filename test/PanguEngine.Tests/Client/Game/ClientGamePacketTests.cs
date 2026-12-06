using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using PanguEngine.Audio;
using PanguEngine.Audio.Backend;
using PanguEngine.Audio.Decoding;
using PanguEngine.Client;
using PanguEngine.Client.Game;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Registries;
using PanguEngine.Resources;
using PanguEngine.World.Blocks;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;

namespace PanguEngine.Tests.Client.Game;

public sealed class ClientGamePacketTests
{
    [Fact]
    public void QueuedUpdatesAndFeedbackAreAppliedBeforeDisconnectReason()
    {
        var connection = new InMemoryConnection();
        var id = 1u;
        var initial = new InitialWorldStatePacket(0, id, 0.05, [new(id, default)]);
        var categories = new Registry<SoundCategory>(ResourceKey.Parse("test:sound_category"));
        BuiltinSoundCategories.Register(categories);
        categories.Freeze();
        var events = new Registry<SoundEvent>(ResourceKey.Parse("test:sound_event"));
        BuiltinSoundEvents.Register(events);
        events.Freeze();
        using var resources = new ResourceManager([]);
        var backend = new FeedbackAudioBackend();
        var audio = new AudioSystem(resources, categories, events, NullLogger.Instance, backend);
        audio.Load();
        audio.MarkReady();
        var engine = ClientGameTests.CreateEngine();
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Audio))!.SetValue(engine, audio);
        var game = new ClientGame(engine);
        connection.Publish(initial);
        ClientGameTests.LoadInitialWorld(game, connection);
        var world = game.World;
        var first = new BlockPos(1, 1, 1);
        var second = new BlockPos(2, 1, 1);
        var notifications = new HashSet<BlockPos>();
        world.BlockChanged += position => notifications.Add(position);
        var feedbackTicks = new List<long>();
        backend.OnAvailabilityCheck = () =>
            feedbackTicks.Add(world.Tick);
        connection.Publish(
            new BlockInteractionResultPacket(new(BlockOperation.Place, InteractionStatus.Success, second)));
        connection.Publish(new WorldUpdatePacket(1, [new(id, default)],
            [new(first, BuiltinBlocks.Stone.DefaultState), new(second, BuiltinBlocks.Stone.DefaultState)]));
        connection.Publish(
            new BlockInteractionResultPacket(new(BlockOperation.Break, InteractionStatus.Success, first)));
        connection.Publish(new WorldUpdatePacket(2, [new(id, default)],
            [new(first, BuiltinBlocks.Air.DefaultState)]));
        connection.Publish(
            new BlockInteractionResultPacket(new(BlockOperation.Break, InteractionStatus.NoHit, default)));
        var reason = "This session has ended.";
        connection.Publish(new DisconnectPacket(reason));

        ClientGameTests.RunOnClientThread(async () =>
        {
            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() => game.ReceivePlayPacketsAsync(default));
            Assert.Equal(reason, error.Message);
        });
        Assert.Contains(first, notifications);
        Assert.Contains(second, notifications);
        Assert.True(world.GetBlock(first).IsAir);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(second));
        Assert.Equal(2L, world.Tick);
        Assert.Equal([0L, 1L], feedbackTicks);
        world.Destroy();
        audio.Destroy();
    }

    private sealed class FeedbackAudioBackend : IAudioBackend
    {
        private readonly NullAudioBackend _backend = new();

        internal Action? OnAvailabilityCheck { get; set; }

        public bool IsAvailable
        {
            get
            {
                OnAvailabilityCheck?.Invoke();
                return false;
            }
        }

        public int SourceCapacity => _backend.SourceCapacity;
        public AudioBufferHandle CreateBuffer(PcmAudioData data) => _backend.CreateBuffer(data);
        public void DestroyBuffer(AudioBufferHandle buffer) => _backend.DestroyBuffer(buffer);
        public bool TryRentSource(out AudioSourceHandle source) => _backend.TryRentSource(out source);
        public void Play(AudioSourceHandle source, AudioBufferHandle buffer, AudioSourceSettings settings) =>
            _backend.Play(source, buffer, settings);
        public void Pause(AudioSourceHandle source) => _backend.Pause(source);
        public void Resume(AudioSourceHandle source) => _backend.Resume(source);
        public void Stop(AudioSourceHandle source) => _backend.Stop(source);
        public void Update(AudioSourceHandle source, AudioSourceSettings settings) => _backend.Update(source, settings);
        public AudioBackendSourceState GetState(AudioSourceHandle source) => _backend.GetState(source);
        public void ReturnSource(AudioSourceHandle source) => _backend.ReturnSource(source);
        public void SetListener(AudioListenerState listener) => _backend.SetListener(listener);
        public void Destroy() => _backend.Destroy();
    }
}
