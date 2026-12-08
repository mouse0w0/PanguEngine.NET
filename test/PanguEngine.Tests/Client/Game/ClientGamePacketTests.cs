using System.Text;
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
using PanguEngine.World.Items;
using Silk.NET.Maths;

namespace PanguEngine.Tests.Client.Game;

public sealed class ClientGamePacketTests
{
    [Fact]
    public void QueuedUpdatesAndFeedbackAreAppliedBeforeDisconnectReason()
    {
        var connection = new InMemoryConnection();
        var id = 1u;
        var initial = new InitialWorldStatePacket(0, id, 0.05, [new(id, default, 0)]);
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
        connection.Publish(new PlaySoundAtPacket(BuiltinSoundEvents.BlockPlace, new(2.5, 1.5, 1.5), 1, 1, 0));
        connection.Publish(
            new InteractionResultPacket(InteractionAction.Use, new(InteractionStatus.Success, second)));
        connection.Publish(new WorldUpdatePacket(1, [new(id, default, 0)],
            [new(first, BuiltinBlocks.Stone.DefaultState), new(second, BuiltinBlocks.Stone.DefaultState)]));
        connection.Publish(
            new InteractionResultPacket(InteractionAction.Pick, new(InteractionStatus.Success, second)));
        connection.Publish(
            new InteractionResultPacket(InteractionAction.Use, new(InteractionStatus.Success)));
        connection.Publish(new PlaySoundAtPacket(BuiltinSoundEvents.BlockBreak, new(1.5, 1.5, 1.5), 1, 1, 0));
        connection.Publish(
            new InteractionResultPacket(InteractionAction.Attack, new(InteractionStatus.Success, first)));
        connection.Publish(new WorldUpdatePacket(2, [new(id, default, BuiltinIdTables.Item.GetId(BuiltinItems.Dirt))],
            [new(first, BuiltinBlocks.Air.DefaultState)]));
        connection.Publish(
            new InteractionResultPacket(InteractionAction.Attack, new(InteractionStatus.NoHit)));
        var reason = "This session has ended.";
        connection.Publish(new DisconnectPacket(reason));

        ClientGameTests.RunOnClientThread(async () =>
        {
            var error = await Assert.ThrowsAsync<ConnectionClosedException>(() =>
                game.ReceivePlayPacketsAsync(default));
            Assert.Equal(reason, error.Message);
        });
        Assert.Contains(first, notifications);
        Assert.Contains(second, notifications);
        Assert.True(world.GetBlock(first).IsAir);
        Assert.Same(BuiltinBlocks.Stone.DefaultState, world.GetBlock(second));
        Assert.Equal(2L, world.Tick);
        Assert.Same(BuiltinItems.Dirt, world.Player.HeldItem);
        Assert.Equal([0L, 1L], feedbackTicks);
        world.Destroy();
        audio.Destroy();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SoundPacketsReachAudioWithTheirParametersAndDefinition(bool spatial)
    {
        const long seed = 0x61C8864680B583EBL;
        const float volume = 0.4f;
        const float pitch = 1.5f;
        var category = BuiltinSoundCategories.SoundEffects;
        var categories = new Registry<SoundCategory>(ResourceKey.Parse("test:sound_category"));
        categories.Register(ResourceKey.Parse("test:effects"), category);
        categories.Freeze();
        var sound = new SoundEvent(category, broadcastDistance: 3,
            referenceDistance: 2, maxDistance: 40, rolloffFactor: 0.25f);
        var events = new Registry<SoundEvent>(ResourceKey.Parse("test:sound_event"));
        events.Register(ResourceKey.Parse("test:packet_sound"), sound);
        events.Freeze();
        using var resources = new ResourceManager([new PacketSoundResources()]);
        var backend = new PacketAudioBackend();
        var audio = new AudioSystem(resources, categories, events, NullLogger.Instance,
            backend, new UnexpectedAudioRandom(),
            new Dictionary<string, IAudioDecoder>(StringComparer.Ordinal) { [".ogg"] = new PacketSoundDecoder() });
        audio.Load();
        audio.MarkReady();
        if (spatial)
            audio.PlayAt(sound, Vector3D<double>.Zero,
                sound.ReferenceDistance, sound.MaxDistance, sound.RolloffFactor, volume, pitch, seed);
        else
            audio.Play(sound, volume, pitch, seed);
        var expected = Assert.Single(backend.Plays);
        backend.Plays.Clear();

        var connection = new InMemoryConnection();
        var engine = ClientGameTests.CreateEngine();
        typeof(ClientEngine).GetProperty(nameof(ClientEngine.Audio))!.SetValue(engine, audio);
        var game = new ClientGame(engine);
        const uint id = 1;
        connection.Publish(new InitialWorldStatePacket(0, id, 0.05,
            [new(id, default, BuiltinIdTables.Item.GetId(BuiltinItems.Stone))]));
        ClientGameTests.LoadInitialWorld(game, connection);
        if (spatial)
            connection.Publish(new PlaySoundAtPacket(sound, Vector3D<double>.Zero, volume, pitch, seed));
        else
            connection.Publish(new PlaySoundPacket(sound, volume, pitch, seed));
        connection.Publish(new DisconnectPacket("Sound playback check completed."));
        try
        {
            ClientGameTests.RunOnClientThread(async () =>
                await Assert.ThrowsAsync<ConnectionClosedException>(() => game.ReceivePlayPacketsAsync(default)));
            Assert.Equal(expected, Assert.Single(backend.Plays));
        }
        finally
        {
            game.World.Destroy();
            audio.Destroy();
        }
    }

    private sealed class PacketAudioBackend : IAudioBackend
    {
        private uint _nextBuffer = 1;
        private uint _rented;

        internal List<(AudioBufferHandle Buffer, AudioSourceSettings Settings)> Plays { get; } = [];
        public bool IsAvailable => true;
        public int SourceCapacity => 2;
        public AudioBufferHandle CreateBuffer(PcmAudioData data) => new(_nextBuffer++);

        public void DestroyBuffer(AudioBufferHandle buffer)
        {
        }

        public bool TryRentSource(out AudioSourceHandle source)
        {
            if (_rented >= SourceCapacity)
            {
                source = default;
                return false;
            }

            source = new(++_rented);
            return true;
        }

        public void Play(AudioSourceHandle source, AudioBufferHandle buffer, AudioSourceSettings settings) =>
            Plays.Add((buffer, settings));

        public void Pause(AudioSourceHandle source)
        {
        }

        public void Resume(AudioSourceHandle source)
        {
        }

        public void Stop(AudioSourceHandle source)
        {
        }

        public void Update(AudioSourceHandle source, AudioSourceSettings settings)
        {
        }

        public AudioBackendSourceState GetState(AudioSourceHandle source) => AudioBackendSourceState.Playing;

        public void ReturnSource(AudioSourceHandle source)
        {
        }

        public void SetListener(AudioListenerState listener)
        {
        }

        public void Destroy()
        {
        }
    }

    private sealed class PacketSoundResources : IResourceSource
    {
        private static readonly byte[] Definition = Encoding.UTF8.GetBytes("""
                                                                           { "variants": ["sounds/first.ogg", "sounds/second.ogg"] }
                                                                           """);

        public bool Exists(string resourcePath) => resourcePath is
            "test/sound_events/packet_sound.json" or "test/sounds/first.ogg" or "test/sounds/second.ogg";

        public Stream Open(string resourcePath) => resourcePath.EndsWith(".json", StringComparison.Ordinal)
            ? new MemoryStream(Definition, writable: false)
            : new MemoryStream([1], writable: false);

        public IEnumerable<Resource> List(string directoryPath, bool recursive = false) => [];

        public void Dispose()
        {
        }
    }

    private sealed class PacketSoundDecoder : IAudioDecoder
    {
        public PcmAudioData Decode(Stream stream) => new([0], 1, 44100);
    }

    private sealed class UnexpectedAudioRandom : IAudioRandom
    {
        public long NextSeed() => throw new InvalidOperationException("The packet seed must be used.");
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