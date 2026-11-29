using System.Diagnostics;
using PanguEngine.Audio;
using PanguEngine.Client.Input;
using PanguEngine.Client.World;
using PanguEngine.Input;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.World.Chunking;
using PanguEngine.World.Interaction;
using Silk.NET.Maths;

namespace PanguEngine.Client.Game;

/// <summary>
/// Represents the local client game instance.
/// </summary>
public sealed class ClientGame
{
    private readonly AudioSystem _audio;
    private readonly Stopwatch _displayClock = Stopwatch.StartNew();
    private readonly ClientEngine _engine;
    private readonly InputManager _input;
    private IDisposable _gameContextActivation = null!;
    private PlayerInputController _playerInput = null!;

    /// <summary>Creates the local game without loading a world.</summary>
    /// <param name="engine">The engine that owns this game.</param>
    internal ClientGame(ClientEngine engine)
    {
        _engine = engine;
        _input = engine.Input;
        _audio = engine.Audio;
    }

    /// <summary>The local client world state.</summary>
    /// <remarks>Access is valid only after the initial world has been created.</remarks>
    public ClientWorld World { get; private set; } = null!;

    /// <summary>The local client camera.</summary>
    public Camera Camera { get; private set; } = null!;

    /// <summary>The display block selected by the current camera ray, or null when it misses.</summary>
    public BlockHit? SelectedBlock { get; private set; }

    /// <summary>The client session available after initial world loading.</summary>
    internal ClientSession Session { get; private set; } = null!;

    /// <summary>The current display time, in seconds.</summary>
    internal double DisplayTimeSeconds => _displayClock.Elapsed.TotalSeconds;

    /// <summary>Queues a registered custom Play packet for the server.</summary>
    /// <param name="packet">The packet to send. Do not modify it or its payload after queueing it.</param>
    /// <returns>Whether the packet was queued, not whether the server received it.</returns>
    /// <remarks>Call from the client game thread.</remarks>
    public bool TrySendPacket(ServerboundPacket packet) =>
        PacketCodec.HasPlayId(packet) && Session.TrySendPacket(packet);

    /// <summary>Loads the initial world and initializes the local game state.</summary>
    /// <param name="connection">The prepared Play connection.</param>
    /// <remarks>Call once on the client thread before publishing the game.</remarks>
    internal void Initialize(IClientConnection connection)
    {
        var initial = LoadInitialWorld(connection);
        Session = new ClientSession(connection, World, initial, DisplayTimeSeconds);
        Session.OperationCompleted += OnOperationCompleted;
        Camera = new Camera(initial.Player.Position, initial.Player.Yaw, initial.Player.Pitch);
        _playerInput = new PlayerInputController(Camera);

        _gameContextActivation = _input.ActivateContext(BuiltinInputContexts.Game);
        _input.StateInvalidated += ClearInput;
        _input.RegisterHandler(BuiltinInputActions.Move, HandleMove);
        _input.RegisterHandler(BuiltinInputActions.Look, HandleLook);
        _input.RegisterHandler(BuiltinInputActions.BreakBlock, HandleBreakBlock);
        _input.RegisterHandler(BuiltinInputActions.PlaceBlock, HandlePlaceBlock);
        _input.RegisterHandler(
            BuiltinInputActions.CapturePointer,
            HandleCapturePointer);
    }

    internal void ReceivePending() => Session.ReceivePending(this);

    /// <summary>
    /// Prepares resources for the next client frame.
    /// </summary>
    /// <param name="clientAlpha">The client update interpolation factor for UI presentation.</param>
    internal void PrepareFrame(double clientAlpha)
    {
        var alpha = Session.GetInterpolationAlpha(DisplayTimeSeconds);
        var position = World.Player.Position;
        Camera.Position = position.Previous + (position.Current - position.Previous) * alpha;
        SelectedBlock = RaycastSelection(Camera.Position, Camera.Forward);
        _audio.SetListener(new AudioListenerState(Camera.Position, Camera.Forward, Vector3D<double>.UnitY));
        _engine.Renderer.PrepareFrame(Camera, clientAlpha, alpha);
    }

    /// <summary>
    /// Draws a frame for the client game.
    /// </summary>
    internal void DrawFrame()
    {
        _engine.Renderer.DrawFrame(Camera, SelectedBlock);
    }

    internal void BeginClose() => Session.BeginClose();

    /// <summary>
    /// Releases resources owned by the client game.
    /// </summary>
    internal void Destroy()
    {
        Session.BeginClose();
        _input.StateInvalidated -= ClearInput;
        _gameContextActivation.Dispose();
        Session.CloseConnection();
        World.Destroy();
    }

    private InitialWorldStatePacket LoadInitialWorld(IClientConnection connection)
    {
        var started = Stopwatch.GetTimestamp();
        var first = WaitForWorldPacket(connection, started);
        if (first is not InitialWorldStatePacket initial)
            throw new ConnectionClosedException("Expected initial world metadata.");
        World = new ClientWorld();
        initial.Type.Handle(this, initial);
        var chunks = new HashSet<ChunkPos>();
        while (true)
        {
            var packet = WaitForWorldPacket(connection, started);
            if (packet is ChunkDataPacket chunk && chunks.Count < initial.ChunkCount && chunks.Add(chunk.Position))
                chunk.Type.Handle(this, chunk);
            else if (packet is InitialWorldCompletePacket && chunks.Count == initial.ChunkCount)
            {
                packet.Type.Handle(this, packet);
                return initial;
            }
            else
                throw new ConnectionClosedException("Invalid initial world sequence.");
        }
    }

    private ClientboundPacket WaitForWorldPacket(IClientConnection connection, long started)
    {
        while (true)
        {
            var remaining = NetworkLimits.InitialTimeout - Stopwatch.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero)
                throw new ConnectionClosedException("Initial world loading timed out.");

            var packet = connection.WaitForPacket(remaining);
            if (packet is ClientboundHeartbeatPacket)
            {
                packet.Type.Handle(this, packet);
                continue;
            }

            if (packet is DisconnectPacket)
                packet.Type.Handle(this, packet);
            return packet;
        }
    }

    private void OnOperationCompleted(InteractionResult result)
    {
        _audio.PlayAt(result.Operation == BlockOperation.Break
            ? BuiltinSoundEvents.BlockBreak
            : BuiltinSoundEvents.BlockPlace, GetBlockCenter(result.Position));
    }

    private InputHandling HandleMove(InputActionEvent args)
    {
        if (!Session.CanSubmitInput)
            return InputHandling.Pass;
        SubmitCurrentInput();
        return InputHandling.Handled;
    }

    private InputHandling HandleLook(InputActionEvent args)
    {
        if (args.Phase != InputActionPhase.Updated || !_input.IsPointerCaptured || !Session.CanSubmitInput)
            return InputHandling.Pass;

        var delta = args.Value.Axis2D;
        _playerInput.ApplyMouseDelta(new Vector2D<float>((float)delta.X, (float)delta.Y));
        SubmitCurrentInput();
        return InputHandling.Handled;
    }

    private InputHandling HandleBreakBlock(InputActionEvent args) =>
        HandleInteractionRequest(BlockOperation.Break, args);

    private InputHandling HandlePlaceBlock(InputActionEvent args) =>
        HandleInteractionRequest(BlockOperation.Place, args);

    private InputHandling HandleInteractionRequest(BlockOperation operation, InputActionEvent args)
    {
        if (args.Phase == InputActionPhase.Started && Session.CanSubmitInput)
        {
            Session.RequestInteraction(operation, Camera.Yaw, Camera.Pitch);
            return InputHandling.Handled;
        }

        return InputHandling.Pass;
    }

    private InputHandling HandleCapturePointer(InputActionEvent args)
    {
        if (args.Phase != InputActionPhase.Started || _input.IsPointerCaptured)
            return InputHandling.Pass;

        return _input.TryCapturePointer()
            ? InputHandling.Handled
            : InputHandling.Pass;
    }

    private void SubmitCurrentInput()
    {
        Session.RefreshInput(_input, Camera.Yaw, Camera.Pitch);
    }

    private void ClearInput() => SubmitCurrentInput();

    private BlockHit? RaycastSelection(Vector3D<double> position, Vector3D<double> direction)
    {
        var ray = new Ray3D<double>(position, direction);
        return BlockRaycaster.TryRaycast(
            World,
            ray,
            5d,
            out var hit)
            ? hit
            : null;
    }

    private static Vector3D<double> GetBlockCenter(BlockPos position) =>
        new(position.X + 0.5, position.Y + 0.5, position.Z + 0.5);
}