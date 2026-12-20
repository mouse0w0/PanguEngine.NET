using System.Diagnostics;
using PanguEngine.Audio;
using PanguEngine.Client.Input;
using PanguEngine.Client.UI;
using PanguEngine.Client.World;
using PanguEngine.Input;
using PanguEngine.Network;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Packets.Serverbound;
using PanguEngine.Server;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Client.Game;

/// <summary>Owns one client game from connection through world loading, play, and closure.</summary>
public sealed class ClientGame
{
    private readonly ClientEngine _engine;
    private readonly AudioSystem _audio;
    private readonly InputManager _input;
    private readonly Stopwatch _displayClock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();

    private IClientConnection? _connection;
    private ClientWorld? _world;
    private bool _closing;

    private double _stepSeconds;
    private double _interpolationStart;

    private IDisposable? _gameContextActivation;
    private PlayerInputController _playerInput = null!;

    /// <summary>Creates a client game before its connection has been started.</summary>
    /// <param name="engine">The engine that owns this game.</param>
    internal ClientGame(ClientEngine engine)
    {
        _engine = engine;
        _input = engine.Input;
        _audio = engine.Audio;
    }

    /// <summary>Gets whether the game's input resources are active and exit has not been requested.</summary>
    public bool IsPlaying => _gameContextActivation is not null && !_closing;

    /// <summary>Gets the current world, whose player is ready when the engine publishes this game.</summary>
    /// <exception cref="InvalidOperationException">No current world is available.</exception>
    public ClientWorld World => _world ?? throw new InvalidOperationException("The client world is not available.");

    /// <summary>Gets the local camera, available during play.</summary>
    public Camera Camera { get; private set; } = null!;

    /// <summary>The display block selected by the current camera ray, or null when it misses.</summary>
    public BlockHit? SelectedBlock { get; private set; }

    internal ChatHistory Chat { get; } = new();
    internal ServerEngine? IntegratedServer { get; private set; }
    internal string? FailureReason { get; private set; }
    internal double DisplayTimeSeconds => _displayClock.Elapsed.TotalSeconds;

    private bool CanSubmitInput => IsPlaying && _connection is { IsClosed: false };

    /// <summary>Runs this game until exit or disconnection and closes its resources after normal completion.</summary>
    /// <param name="username">The player name used for this connection.</param>
    /// <param name="address">The remote address, or null to start an integrated server.</param>
    /// <param name="mods">The client's loaded mod versions.</param>
    /// <param name="status">Displays connection and initial world loading status.</param>
    /// <returns>A task that completes when the game has closed, or faults with an unexpected error.</returns>
    internal async Task RunAsync(string username, NetworkAddress? address, IReadOnlyList<ModVersionEntry> mods,
        IStatusDisplay? status = null)
    {
        try
        {
            _stop.Token.ThrowIfCancellationRequested();
            status?.Text = "正在连接";
            await ConnectAsync(username, address, mods);

            status?.Text = "正在加载世界";
            await Task.Yield();
            var initial = await WaitForWorldAsync(_stop.Token);
            _stop.Token.ThrowIfCancellationRequested();
            EnterWorld(initial);
            _engine.PublishGame(this, status);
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
    /// <param name="username">The player name used for this connection.</param>
    /// <param name="address">The remote address, or null to start an integrated server.</param>
    /// <param name="mods">The client's loaded mod versions.</param>
    private async Task ConnectAsync(string username, NetworkAddress? address, IReadOnlyList<ModVersionEntry> mods)
    {
        if (address is { } remote)
        {
            var connection = await TcpClientConnection.ConnectAsync(remote.Host, remote.Port, _stop.Token);
            _connection = connection;
            await connection.SetupAsync(username, Engine.RegistryManager, mods, _stop.Token);
        }
        else
        {
            IntegratedServer = ServerEngine.StartIntegrated();
            _connection = IntegratedServer.ConnectInMemory(username);
        }
    }

    /// <summary>Waits for the first world description before a client world exists.</summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>The server's first world description.</returns>
    internal async Task<InitialWorldStatePacket> WaitForWorldAsync(CancellationToken cancellationToken = default)
    {
        var started = Stopwatch.GetTimestamp();
        var processed = 0;
        while (true)
        {
            var remaining = NetworkLimits.InitialTimeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
                throw new ConnectionClosedException("Initial world loading timed out.");
            var packet = await _connection!.WaitForPacketAsync(remaining, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (Stopwatch.GetElapsedTime(started) >= NetworkLimits.InitialTimeout)
                throw new ConnectionClosedException("Initial world loading timed out.");
            if (packet is DisconnectPacket disconnected)
                throw new ConnectionClosedException(disconnected.Reason);
            if (packet is InitialWorldStatePacket initial)
                return initial;
            if (packet is not ClientboundHeartbeatPacket)
                throw new ConnectionClosedException("Expected initial world metadata.");
            if (++processed == 16)
            {
                processed = 0;
                await Task.Yield();
            }
        }
    }

    /// <summary>Enters a world and enables its display and player input.</summary>
    /// <param name="initial">The server's description of the world being entered.</param>
    internal void EnterWorld(InitialWorldStatePacket initial)
    {
        DeactivateWorld();
        InitializeWorld(initial);

        _engine.Renderer.AttachWorld(World);
        _gameContextActivation = _input.ActivateContext(BuiltinInputContexts.Game);
        _input.StateInvalidated += SubmitCurrentInput;
    }

    /// <summary>Replaces the current world and establishes its player and camera.</summary>
    /// <param name="initial">The server's description of the world being entered.</param>
    internal void InitializeWorld(InitialWorldStatePacket initial)
    {
        _world?.Destroy();
        _world = new ClientWorld();
        World.ApplyInitial(initial);
        ResetWorldTiming(initial.StepSeconds, DisplayTimeSeconds);
        var player = World.Player;
        Camera = new Camera(player.Position, player.Yaw, player.Pitch);
        _playerInput = new PlayerInputController(Camera);
        SelectedBlock = null;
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
        _closing = true;
        IntegratedServer?.RequestShutdown();
        _stop.Cancel();
    }

    private async Task CloseAsync(IStatusDisplay? status)
    {
        if (FailureReason is not null)
            status?.Text = "正在结束连接";
        _closing = true;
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
        var activation = _gameContextActivation;
        _gameContextActivation = null;
        _input.StateInvalidated -= SubmitCurrentInput;
        _input.ReleasePointer();
        activation.Dispose();
        _engine.Renderer.DetachWorld();
    }

    internal void Update()
    {
        if (IsPlaying && IntegratedServer?.IsPaused != true)
            World.Entities.TickClient();
    }

    /// <summary>Prepares the game's display state for the next frame.</summary>
    /// <returns>The world interpolation factor used for this frame.</returns>
    internal double PrepareFrame()
    {
        var alpha = GetInterpolationAlpha(DisplayTimeSeconds);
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

    /// <summary>Applies an update to the current world at the specified display time.</summary>
    /// <param name="update">The authoritative world update.</param>
    /// <param name="now">The game's display time when handling the update, in seconds.</param>
    internal void ApplyWorldUpdate(WorldUpdatePacket update, double now)
    {
        if (update.Players.All(player => player.NetworkId != World.PlayerNetworkId))
            throw new ConnectionClosedException("The controlled player is missing from the server update.");
        _interpolationStart = now;
        World.Apply(update);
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
        SubmitCurrentInput();
        return InputHandling.Handled;
    }

    internal InputHandling HandleLook(InputActionEvent args)
    {
        if (!CanSubmitInput || args.Phase != InputActionPhase.Updated || !_input.IsPointerCaptured)
            return InputHandling.Pass;
        var delta = args.Value.Axis2D;
        _playerInput.ApplyMouseDelta(new Vector2D<float>((float)delta.X, (float)delta.Y));
        SubmitCurrentInput();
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
        if (!IsPlaying || args.Phase != InputActionPhase.Started || _input.IsPointerCaptured)
            return InputHandling.Pass;
        return _input.TryCapturePointer() ? InputHandling.Handled : InputHandling.Pass;
    }

    internal bool TrySubmitChat(string text)
    {
        if (!CanSubmitInput || !_connection!.TrySend(new ChatInputPacket(text)))
            return false;

        Chat.RecordInput(text);
        return true;
    }

    private InputHandling HandleInteractionRequest(InteractionAction action, InputActionEvent args)
    {
        if (CanSubmitInput && args.Phase == InputActionPhase.Started)
        {
            _connection!.TrySend(new InteractionPacket(action, Camera.Yaw, Camera.Pitch));
            return InputHandling.Handled;
        }

        return InputHandling.Pass;
    }

    private void SubmitCurrentInput()
    {
        if (!CanSubmitInput)
            return;
        var movement = _input.GetValue(BuiltinInputActions.Move).Axis2D;
        _connection!.TrySend(new InputStatePacket(movement.Y, movement.X, Camera.Yaw, Camera.Pitch));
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