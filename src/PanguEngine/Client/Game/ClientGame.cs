using System.Diagnostics;
using PanguEngine.Audio;
using PanguEngine.Client.Input;
using PanguEngine.Client.UI;
using PanguEngine.Client.UI.Scenes;
using PanguEngine.Client.World;
using PanguEngine.Input;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Server;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Client.Game;

/// <summary>Owns one client game from connection through world loading, play, and closure.</summary>
public sealed class ClientGame
{
    private const string EnteringWorldMessage = "正在进入目标世界";

    private readonly ClientEngine _engine;
    private readonly string _username;
    private readonly AudioSystem _audio;
    private readonly InputManager _input;
    private readonly PlayerInputController _playerInput;
    private readonly Stopwatch _displayClock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();

    private IClientConnection? _connection;
    private ClientWorld? _world;
    private bool _closing;

    private double _stepSeconds;
    private double _interpolationStart;

    private IDisposable? _gameContextActivation;
    private PlayerMove _moveBaseline;
    private PlayerLook _lookBaseline;

    /// <summary>Creates a client game before its connection has been started.</summary>
    /// <param name="engine">The engine that owns this game.</param>
    /// <param name="username">The player name used for this connection.</param>
    internal ClientGame(ClientEngine engine, string username)
    {
        _engine = engine;
        _username = username;
        PlayerList = new ClientPlayerList(username);
        _input = engine.Input;
        _audio = engine.Audio;
        _playerInput = new PlayerInputController(Camera);
    }

    /// <summary>Gets whether the game's input resources are active and exit has not been requested.</summary>
    public bool IsPlaying => _gameContextActivation is not null && !_closing;

    /// <summary>Gets the current world, whose player is ready when the engine publishes this game.</summary>
    /// <exception cref="InvalidOperationException">No current world is available.</exception>
    public ClientWorld World => _world ?? throw new InvalidOperationException("The client world is not available.");

    /// <summary>The latest server-wide player list, empty until the first snapshot arrives.</summary>
    public IReadOnlyList<PlayerInfo> OnlinePlayers => PlayerList.Players;

    /// <summary>The local player's entry in the latest snapshot, or null before it arrives.</summary>
    public PlayerInfo? LocalPlayer => PlayerList.LocalPlayer;

    /// <summary>Gets the local camera shared by all worlds in this game.</summary>
    public Camera Camera { get; } = new();

    /// <summary>The display block selected by the current camera ray, or null when it misses.</summary>
    public BlockHit? SelectedBlock { get; private set; }

    internal ChatHistory Chat { get; } = new();
    internal ClientPlayerList PlayerList { get; }

    internal bool IsPlayerListRequested => IsPlaying && IntegratedServer is null &&
                                           _input.GetValue(BuiltinInputActions.ShowPlayerList).Button &&
                                           _engine.Ui.CurrentMenu is null;

    internal ConnectionStatistics NetworkStatistics => _connection!.Statistics;
    internal ServerEngine? IntegratedServer { get; private set; }
    internal string? FailureReason { get; private set; }
    internal double DisplayTimeSeconds => _displayClock.Elapsed.TotalSeconds;

    internal IStatusDisplay? EntryStatus { get; private set; }
    internal bool IsEnteringWorld => EntryStatus is not null;
    internal bool HasEntryData { get; private set; }
    internal ChunkPos? EntryChunk { get; private set; }

    private bool CanSubmitInput => IsPlaying && !IsEnteringWorld && _connection is { IsClosed: false };

    /// <summary>Runs this game until exit or disconnection and closes its resources after normal completion.</summary>
    /// <param name="address">The remote address, or null to start an integrated server.</param>
    /// <param name="mods">The client's loaded mod versions.</param>
    /// <param name="status">Displays connection and initial world loading status.</param>
    /// <returns>A task that completes when the game has closed, or faults with an unexpected error.</returns>
    internal async Task RunAsync(NetworkAddress? address, IReadOnlyList<ModVersionEntry> mods,
        IStatusDisplay? status = null)
    {
        try
        {
            _stop.Token.ThrowIfCancellationRequested();
            status?.Text = "正在连接";
            await ConnectAsync(address, mods);

            status?.Text = EnteringWorldMessage;
            await Task.Yield();
            var initial = await WaitForWorldAsync(_stop.Token);
            _stop.Token.ThrowIfCancellationRequested();
            EnterWorld(initial, status);
            _engine.PublishGame(this);
            status = null;

            while (true)
            {
                await Task.Yield();
                initial = await ReceivePlayPacketsAsync(_stop.Token);
                _stop.Token.ThrowIfCancellationRequested();
                EnterWorld(initial);
            }
        }
        catch (Exception error) when (error is ConnectionClosedException ||
                                      error is OperationCanceledException && _stop.IsCancellationRequested)
        {
            if (error is ConnectionClosedException && !_stop.IsCancellationRequested)
                FailureReason = error.Message;
        }

        await CloseAsync(status);
    }

    /// <summary>Establishes the connection for a local or remote game.</summary>
    /// <param name="address">The remote address, or null to start an integrated server.</param>
    /// <param name="mods">The client's loaded mod versions.</param>
    private async Task ConnectAsync(NetworkAddress? address, IReadOnlyList<ModVersionEntry> mods)
    {
        if (address is { } remote)
        {
            var connection = await TcpClientConnection.ConnectAsync(remote.Host, remote.Port, _stop.Token);
            _connection = connection;
            await connection.SetupAsync(_username, Engine.RegistryManager, mods, _stop.Token);
        }
        else
        {
            IntegratedServer = ServerEngine.StartIntegrated();
            _connection = IntegratedServer.ConnectInMemory(_username);
        }
    }

    /// <summary>Waits for the first world description before a client world exists.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's first world description.</returns>
    internal async Task<InitialWorldStatePacket> WaitForWorldAsync(CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var packet = await _connection!.WaitForPacketAsync(NetworkLimits.InitialTimeout, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (Stopwatch.GetElapsedTime(started) >= NetworkLimits.InitialTimeout)
            throw new ConnectionClosedException("Initial world loading timed out.");
        if (packet is DisconnectPacket disconnected)
            throw new ConnectionClosedException(disconnected.Reason);
        return packet as InitialWorldStatePacket ??
               throw new ConnectionClosedException("Expected initial world metadata.");
    }

    /// <summary>Enters a world and enables its display and player input.</summary>
    /// <param name="initial">The server's description of the world being entered.</param>
    /// <param name="status">The initial connection's loading display, if any.</param>
    internal void EnterWorld(InitialWorldStatePacket initial, IStatusDisplay? status = null)
    {
        if (_world?.Id == initial.WorldId)
            throw new ConnectionClosedException("The server entered the current world twice.");
        if ((_world is null) != (initial.TeleportId == 0))
            throw new ConnectionClosedException("Invalid world entry teleport identifier.");

        InitializeWorld(initial, status);
        _engine.Renderer.AttachWorld(World);
        ActivateWorldInput(initial.TeleportId);
    }

    /// <summary>Replaces the current world and resets the camera to the new player's pose.</summary>
    /// <param name="initial">The server's description of the world being entered.</param>
    /// <param name="status">The initial connection's loading display, if any.</param>
    internal void InitializeWorld(InitialWorldStatePacket initial, IStatusDisplay? status = null)
    {
        var player = ClientWorld.DecodeInitialPlayer(initial);
        if (_gameContextActivation is not null)
        {
            DeactivateWorldInput();
            var menu = new StatusMenu("加载游戏", EnteringWorldMessage);
            _engine.Ui.Open(menu);
            status = menu;
        }

        ResetWorldEntry(status);
        _world?.Destroy();
        var now = DisplayTimeSeconds;
        _world = new ClientWorld(initial, player, now);
        ResetWorldTiming(initial.StepSeconds, now);

        Camera.Position = player.Position;
        Camera.Yaw = player.Yaw;
        Camera.Pitch = player.Pitch;
        SelectedBlock = null;
    }

    internal void OnEntryFrameEnded(IStatusDisplay status, bool presented)
    {
        if (!presented || !ReferenceEquals(EntryStatus, status))
            return;
        if (ReferenceEquals(_engine.Ui.CurrentMenu, status))
            _engine.Ui.Close();
        ResetInputBaseline();
        ResetWorldEntry(null);
    }

    private void ResetWorldEntry(IStatusDisplay? status)
    {
        EntryStatus = status;
        HasEntryData = false;
        EntryChunk = null;
    }

    /// <summary>Begins tracking input changes for the current world.</summary>
    /// <param name="teleportId">The world entry to confirm, or zero for the first world.</param>
    internal void ActivateWorldInput(uint teleportId)
    {
        _gameContextActivation = _input.ActivateContext(BuiltinInputContexts.Game);
        ResetInputBaseline();
        _input.StateInvalidated += SubmitCurrentInput;
        if (teleportId != 0)
            _connection!.TrySend(new TeleportConfirmPacket(teleportId));
    }

    private void ResetInputBaseline()
    {
        // Another context owner may have kept a key held across the world change.
        _moveBaseline = ReadMovement();
        _lookBaseline = PlayerLook.FromAngles(Camera.Yaw, Camera.Pitch);
    }

    /// <summary>Stops submissions before releasing the current world's input resources.</summary>
    internal void DeactivateWorldInput()
    {
        var activation = _gameContextActivation!;
        _gameContextActivation = null;
        _input.StateInvalidated -= SubmitCurrentInput;
        _input.ReleasePointer();
        activation.Dispose();
    }

    /// <summary>Receives Play packets until the server starts another world or the connection ends.</summary>
    /// <param name="cancellationToken">Requests the receive loop to stop.</param>
    /// <returns>The next world's description.</returns>
    internal async Task<InitialWorldStatePacket> ReceivePlayPacketsAsync(CancellationToken cancellationToken)
    {
        var processed = 0;
        while (true)
        {
            var packet = await _connection!.WaitForPacketAsync(cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (packet is InitialWorldStatePacket initial)
                return initial;
            packet.Type.Handle(this, packet);
            if (++processed == 16)
            {
                processed = 0;
                await Task.Yield();
            }
        }
    }

    /// <summary>Requests the game to end without waiting for resource closure.</summary>
    internal void RequestClose()
    {
        if (_closing)
            return;
        SubmitPendingLook();
        _closing = true;
        ResetWorldEntry(null);
        IntegratedServer?.RequestShutdown();
        _stop.Cancel();
    }

    private async Task CloseAsync(IStatusDisplay? status)
    {
        if (FailureReason is not null)
            status?.Text = "正在结束连接";
        _closing = true;
        ResetWorldEntry(null);
        await _stop.CancelAsync();
        IntegratedServer?.RequestShutdown();
        DeactivateWorld();
        _engine.OnGameClosing(this);
        if (IntegratedServer is { } server)
        {
            await server.DestroyAsync();
            IntegratedServer = null;
        }

        if (_connection is TcpClientConnection remote)
            await remote.CloseAsync();
        else
            _connection?.Close();
        _connection = null;

        _world?.Destroy();
        _world = null;
        _stop.Dispose();
    }

    private void DeactivateWorld()
    {
        if (_gameContextActivation is null)
            return;
        DeactivateWorldInput();
        _engine.Renderer.DetachWorld();
    }

    internal void Update()
    {
        SubmitPendingLook();
        if (IsPlaying && IntegratedServer?.IsPaused != true)
            World.Entities.TickClient();
    }

    /// <summary>Prepares the game's display state for the next frame.</summary>
    /// <returns>The world interpolation factor used for this frame.</returns>
    internal double PrepareFrame()
    {
        var now = DisplayTimeSeconds;
        World.UpdateTime(now);
        var alpha = GetInterpolationAlpha(now);
        var player = World.Player;
        var previous = player.PreviousPosition;
        Camera.Position = previous + (player.Position - previous) * alpha;
        SelectedBlock = RaycastSelection(Camera.Position, Camera.Forward);
        _audio.SetListener(new AudioListenerState(Camera.Position, Camera.Forward, Vector3D<double>.UnitY));
        return alpha;
    }

    private BlockHit? RaycastSelection(Vector3D<double> position, Vector3D<double> direction)
    {
        var ray = new Ray3D<double>(position, direction);
        return BlockRaycaster.TryRaycast(World, ray, 5d, out var hit) ? hit : null;
    }

    internal void ApplyChunk(ChunkDataPacket packet)
    {
        World.ApplyChunk(packet);
        if (!IsEnteringWorld)
            return;

        EntryChunk ??= packet.Position;
        HasEntryData = true;
    }

    /// <summary>Applies an update to the current world at the specified display time.</summary>
    /// <param name="update">The authoritative world update.</param>
    /// <param name="now">The game's display time when handling the update, in seconds.</param>
    internal void ApplyWorldUpdate(WorldUpdatePacket update, double now)
    {
        _interpolationStart = now;
        World.Apply(update);
        if (!IsEnteringWorld || EntryChunk is { } target && World.Chunks.TryGetChunk(target, out _))
            return;

        // The update ends a load/unload batch and supplies the new authoritative position.
        HasEntryData = true;
        EntryChunk = null;
        var origin = World.Player.Position;
        foreach (var chunk in World.Chunks.EnumerateChunks())
        {
            if (EntryChunk is not { } nearest || ChunkPos.CompareDistance(chunk.Position, nearest, origin) < 0)
                EntryChunk = chunk.Position;
        }
    }

    internal void ApplyTeleport(EntityTeleportPacket packet)
    {
        var target = World.ApplyTeleport(packet);
        if (target != World.Player || packet.TeleportId == 0 || packet.Look is not { } look)
            return;

        Camera.Yaw = look.Yaw;
        Camera.Pitch = look.Pitch;
        if (_connection!.TrySend(new TeleportConfirmPacket(packet.TeleportId)))
            TrySubmitFullInput();
    }

    internal void ResetWorldTiming(double stepSeconds, double now)
    {
        _stepSeconds = stepSeconds;
        _interpolationStart = now;
    }

    internal double GetInterpolationAlpha(double now) => Math.Clamp((now - _interpolationStart) / _stepSeconds, 0, 1);

    internal InputHandling HandleMove(InputActionEvent args)
    {
        if (!CanSubmitInput)
            return InputHandling.Pass;
        if (ReadMovementChange() is { } move)
            TrySendInput(move);
        return InputHandling.Handled;
    }

    internal InputHandling HandleLook(InputActionEvent args)
    {
        if (!CanSubmitInput || args.Phase != InputActionPhase.Updated || !_input.IsPointerCaptured)
            return InputHandling.Pass;
        var delta = args.Value.Axis2D;
        _playerInput.ApplyMouseDelta(new Vector2D<float>((float)delta.X, (float)delta.Y));
        return InputHandling.Handled;
    }

    internal InputHandling HandleAttack(InputActionEvent args) =>
        HandleInteractionRequest(InteractionAction.Attack, args);

    internal InputHandling HandleUse(InputActionEvent args) =>
        HandleInteractionRequest(InteractionAction.Use, args);

    internal InputHandling HandlePick(InputActionEvent args) =>
        HandleInteractionRequest(InteractionAction.Pick, args);

    internal InputHandling HandleCapturePointer(InputActionEvent args)
    {
        if (!IsPlaying || IsEnteringWorld || args.Phase != InputActionPhase.Started || _input.IsPointerCaptured)
            return InputHandling.Pass;
        return _input.TryCapturePointer() ? InputHandling.Handled : InputHandling.Pass;
    }

    internal bool TrySubmitChat(string text)
    {
        if (!CanSubmitInput || !TrySendInput(ReadMovementChange()) || !_connection!.TrySend(new ChatInputPacket(text)))
            return false;

        Chat.RecordInput(text);
        return true;
    }

    private InputHandling HandleInteractionRequest(InteractionAction action, InputActionEvent args)
    {
        if (CanSubmitInput && args.Phase == InputActionPhase.Started)
        {
            TrySendInput(ReadMovementChange(), action);
            return InputHandling.Handled;
        }

        return InputHandling.Pass;
    }

    private PlayerMove ReadMovement()
    {
        var movement = _input.GetValue(BuiltinInputActions.Move).Axis2D;
        return PlayerMove.FromAxes(movement.Y, movement.X);
    }

    private PlayerMove? ReadMovementChange()
    {
        var move = ReadMovement();
        return move != _moveBaseline ? move : null;
    }

    private void SubmitPendingLook()
    {
        if (CanSubmitInput)
            TrySendInput();
    }

    private void SubmitCurrentInput()
    {
        if (CanSubmitInput)
            TrySendInput(ReadMovementChange());
    }

    /// <summary>Resubmits the current persistent input even when it matches the last queued state.</summary>
    internal bool TrySubmitFullInput() => CanSubmitInput && TrySendInput(ReadMovement(), forceLook: true);

    private bool TrySendInput(PlayerMove? move = null, InteractionAction? action = null, bool forceLook = false)
    {
        var look = PlayerLook.FromAngles(Camera.Yaw, Camera.Pitch);
        var sendLook = forceLook || action.HasValue || look != _lookBaseline || move.GetValueOrDefault() != default;
        if (!move.HasValue && !sendLook)
            return true;

        var packet = new PlayerInputPacket(move, sendLook ? look : null, action);
        if (!_connection!.TrySend(packet))
            return false;

        if (move is { } submitted)
            _moveBaseline = submitted;
        if (sendLook)
            _lookBaseline = look;
        return true;
    }

    /// <summary>Plays a non-spatial sound requested by the server.</summary>
    /// <param name="sound">The registered sound event.</param>
    /// <param name="volume">The non-negative volume multiplier.</param>
    /// <param name="pitch">The positive pitch multiplier.</param>
    /// <param name="seed">The playback seed interpreted using local sound resources.</param>
    internal void PlaySound(SoundEvent sound, float volume, float pitch, long seed) =>
        _audio.Play(sound, volume, pitch, seed);

    /// <summary>Plays a spatial sound requested by the server.</summary>
    /// <param name="sound">The registered sound event.</param>
    /// <param name="position">The world-space sound position.</param>
    /// <param name="volume">The non-negative volume multiplier.</param>
    /// <param name="pitch">The positive pitch multiplier.</param>
    /// <param name="seed">The playback seed interpreted using local sound resources.</param>
    internal void PlaySoundAt(SoundEvent sound, Vector3D<double> position, float volume, float pitch, long seed) =>
        _audio.PlayAt(sound, position,
            sound.ReferenceDistance, sound.MaxDistance, sound.RolloffFactor,
            volume, pitch, seed);
}