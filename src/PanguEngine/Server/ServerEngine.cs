using System.Diagnostics;
using System.Net;
using PanguEngine.Network;
using PanguEngine.Network.Packets;
using PanguEngine.Network.Packets.Clientbound;
using PanguEngine.Network.Synchronization;
using PanguEngine.Server.Game;
using PanguEngine.World.Blocks;

namespace PanguEngine.Server;

/// <summary>Owns the authoritative game and its dedicated or integrated server lifetime.</summary>
public sealed class ServerEngine
{
    private readonly InMemoryConnection _connection;
    private readonly object _gate = new();
    private readonly IPEndPoint? _listenEndpoint;
    private readonly PlayerNames _playerNames = new();
    private readonly Thread _thread;
    private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _connectionClaimed;
    private bool _pausedByHost;
    private bool _pausedByCommand;
    private RemoteSession? _pendingLocalSession;
    private bool _reschedule;
    private bool _shutdownRequested;
    private long _tick;

    internal ServerEngine(bool isDedicated, IPEndPoint? listenEndpoint = null)
    {
        IsDedicated = isDedicated;
        _listenEndpoint = listenEndpoint;
        _connection = new InMemoryConnection(_gate);
        _thread = isDedicated
            ? Thread.CurrentThread
            : new Thread(Run)
            {
                IsBackground = true,
                Name = "Pangu integrated server"
            };
    }

    /// <summary>The server running in this process, or null when no server is running.</summary>
    public static ServerEngine? Current { get; private set; }

    /// <summary>Whether this instance runs without a client engine.</summary>
    public bool IsDedicated { get; }

    /// <summary>The game owned by the server thread.</summary>
    public ServerGame Game { get; private set; } = null!;

    /// <summary>The number of completed world simulation steps.</summary>
    public long Tick => Interlocked.Read(ref _tick);

    private bool PauseRequested => _pausedByHost || _pausedByCommand;

    /// <summary>Gets whether the host or a command requests a pause, or sets the host's pause request.</summary>
    public bool IsPaused
    {
        get
        {
            lock (_gate)
                return PauseRequested;
        }
        set
        {
            lock (_gate)
            {
                var wasPaused = PauseRequested;
                _pausedByHost = value;
                if (wasPaused == PauseRequested)
                    return;
                _reschedule = true;
                Monitor.PulseAll(_gate);
            }
        }
    }

    /// <summary>Toggles the command pause on the server thread for subsequent rounds.</summary>
    /// <returns>Whether the command now requests a pause.</returns>
    internal bool ToggleCommandPause()
    {
        lock (_gate)
        {
            _pausedByCommand = !_pausedByCommand;
            return _pausedByCommand;
        }
    }

    /// <summary>Requests normal shutdown without waiting for the server thread.</summary>
    public void RequestShutdown()
    {
        lock (_gate)
        {
            if (_shutdownRequested)
                return;
            _shutdownRequested = true;
            if (!IsDedicated)
                _connection.StopAcceptingRequests(clearPending: PauseRequested);
            Monitor.PulseAll(_gate);
        }
    }

    /// <summary>Stops the server and waits for its world to be destroyed.</summary>
    public void Destroy()
    {
        RequestShutdown();
        WaitForExit();
        if (ReferenceEquals(Current, this))
            Current = null;
    }

    /// <summary>Stops the integrated server and asynchronously waits for its world to be destroyed.</summary>
    /// <returns>A task that completes after shutdown or faults with the server's original error.</returns>
    internal async Task DestroyAsync()
    {
        RequestShutdown();
        await _exited.Task;
        _connection.ThrowIfFaulted();
        if (ReferenceEquals(Current, this))
            Current = null;
    }

    internal static ServerEngine StartIntegrated()
    {
        var server = new ServerEngine(false);
        Current = server;
        server.Start();
        return server;
    }

    internal static void StartDedicated(LaunchOptions options)
    {
        Engine.Initialize(options);
        Current = new ServerEngine(true,
            options.ListenAddress ?? new IPEndPoint(IPAddress.Loopback, NetworkAddress.DefaultPort));
        var server = Current;
        ConsoleCancelEventHandler cancel = (_, args) =>
        {
            args.Cancel = true;
            server.RequestShutdown();
        };
        Console.CancelKeyPress += cancel;
        try
        {
            server.Start();
        }
        finally
        {
            Console.CancelKeyPress -= cancel;
        }

        Engine.Shutdown();
    }

    internal void Start()
    {
        Engine.RegistryManager.AllocateIdTables();
        BlockStateIds.Build();
        if (IsDedicated)
            Run();
        else
            _thread.Start();
    }

    /// <summary>Submits a ready in-process session to the game thread and returns its client endpoint.</summary>
    internal IClientConnection ConnectInMemory(string username = "Player")
    {
        lock (_gate)
        {
            if (IsDedicated)
                throw new InvalidOperationException("Dedicated servers do not accept local connections.");
            _connection.ThrowIfFaulted();
            if (_connectionClaimed || _shutdownRequested)
                throw new InvalidOperationException("The server cannot accept another local connection.");
            _playerNames.Reserve(username);
            _pendingLocalSession = new RemoteSession(_connection, username, _playerNames);
            _connectionClaimed = true;
            Monitor.PulseAll(_gate);
            return _connection;
        }
    }

    /// <summary>Runs one dedicated Play round, preserving the existing connection order for applying player input.</summary>
    internal static void RunDedicatedPlayRound(ServerGame game,
        IReadOnlyList<DedicatedSession> sessions, bool paused, bool shutdown, ref long tick)
    {
        game.BeginTick(paused, shutdown);
        var batches = new (Player? Player, IReadOnlyList<ServerboundPacket> Packets)[sessions.Count];
        for (var i = 0; i < sessions.Count; i++)
        {
            var entry = sessions[i];
            if (shutdown && entry.Player is null)
                entry.Session.Disconnect("The server is shutting down.");
            var packets = CollectPlayPackets(game, entry.Session, ref entry.Player);
            batches[i] = (entry.Player, packets);
        }

        if (!shutdown)
            game.PlayerManager.PublishPlayerListIfDue(Stopwatch.GetTimestamp());

        for (var i = 0; i < batches.Length; i++)
        {
            ref var batch = ref batches[i];
            if (batch.Player is { } player)
                game.Apply(player, batch.Packets, shutdown);
        }

        game.AdvanceTick(advance: !paused && !shutdown);
        Interlocked.Exchange(ref tick, game.Tick);
        var publishUpdates = !paused || shutdown;
        if (publishUpdates)
            game.BeginPublication();
        for (var i = 0; i < batches.Length; i++)
        {
            var batch = batches[i];
            if (publishUpdates && batch.Player is { } player)
                PublishPlayUpdate(game, player);
            if (shutdown)
                sessions[i].Session.Disconnect("The server is shutting down.");
        }

        if (publishUpdates)
            game.FinishPublication();
    }

    internal static void RemoveClosedDedicatedSessions(ServerGame game,
        TcpConnectionListener listener, List<DedicatedSession> sessions)
    {
        foreach (var entry in sessions.Where(entry => entry.Connection.IsClosed &&
                                                      entry.Session.Preparation.IsCompleted).ToArray())
        {
            entry.Session.Preparation.GetAwaiter().GetResult();
            LeavePlay(game, ref entry.Player);
            entry.Session.ReleaseNameIfClosed();
            listener.Remove(entry.Connection);
            sessions.Remove(entry);
        }
    }

    /// <summary>Hands a ready session to Play, or ends its participation when receiving fails or the session closes.</summary>
    internal static IReadOnlyList<ServerboundPacket> CollectPlayPackets(ServerGame game,
        RemoteSession session, ref Player? player)
    {
        if (TryEnterPlay(game, session, ref player) && session.TryReceiveBatch(out var packets))
            return packets;
        LeavePlay(game, ref player);
        session.ReleaseNameIfClosed();
        return [];
    }

    private void WaitForExit()
    {
        _thread.Join();
        _connection.ThrowIfFaulted();
    }

    private void Run()
    {
        if (IsDedicated)
        {
            RunDedicated();
            return;
        }

        try
        {
            Game = new ServerGame(this);
            var clock = Stopwatch.StartNew();
            var deadline = ServerGame.StepSeconds;
            RemoteSession? session = null;
            Player? player = null;
            while (true)
            {
                IReadOnlyList<ServerboundPacket> packets = [];
                RemoteSession? pendingSession;
                var clientClosed = false;
                bool paused;
                var shutdownRequested = false;
                lock (_gate)
                {
                    paused = PauseRequested;
                    pendingSession = _pendingLocalSession;
                    if (pendingSession is not null)
                        _pendingLocalSession = null;
                    else if (session is not null && _connection.IsClosed)
                        clientClosed = true;
                    else
                    {
                        shutdownRequested = _shutdownRequested;
                        if (!shutdownRequested)
                        {
                            if (_reschedule)
                            {
                                deadline = clock.Elapsed.TotalSeconds + ServerGame.StepSeconds;
                                _reschedule = false;
                            }

                            var remaining = deadline - clock.Elapsed.TotalSeconds;
                            if (remaining > 0)
                            {
                                Monitor.Wait(_gate, (int)Math.Ceiling(remaining * 1000));
                                continue;
                            }
                        }

                        if (session is not null)
                            packets = CollectPlayPackets(Game, session, ref player);
                    }
                }

                if (pendingSession is not null)
                {
                    Game.SetRoundPaused(paused);
                    if (TryEnterPlay(Game, pendingSession, ref player))
                    {
                        session = pendingSession;
                        Game.PlayerManager.PublishPlayerListIfDue(Stopwatch.GetTimestamp());
                    }
                    else
                    {
                        LeavePlay(Game, ref player);
                        pendingSession.ReleaseNameIfClosed();
                    }

                    continue;
                }

                if (clientClosed)
                {
                    LeavePlay(Game, ref player);
                    session!.ReleaseNameIfClosed();
                    session = null;
                    continue;
                }

                if (shutdownRequested)
                {
                    if (player is { } finalPlayer && packets.Any(ServerGame.IsFinalInput))
                    {
                        Game.BeginTick(shutdown: true);
                        Game.Apply(finalPlayer, packets, shutdown: true);
                        Game.AdvanceTick(advance: false);
                        PublishPlayUpdate(Game, finalPlayer);
                        Game.FinishPublication();
                    }

                    if (session is not null)
                    {
                        session.Disconnect("The server is shutting down.");
                        LeavePlay(Game, ref player);
                        session.ReleaseNameIfClosed();
                    }
                    else
                        _connection.Complete();

                    Game.Destroy();
                    break;
                }

                deadline += ServerGame.StepSeconds;
                Game.BeginTick(paused);
                if (player is not null)
                    Game.Apply(player, packets);
                if (paused)
                    continue;

                Game.AdvanceTick();
                Interlocked.Exchange(ref _tick, Game.Tick);
                if (player is not null)
                    PublishPlayUpdate(Game, player);
                Game.FinishPublication();
            }
        }
        catch (Exception error) when (!IsDedicated)
        {
            _connection.Complete(error);
        }

        _exited.SetResult();
    }

    private void RunDedicated()
    {
        Game = new ServerGame(this);
        Engine.ModManager.RunDedicatedServerSetup();
        Engine.ModManager.RunReady();
        var listener = new TcpConnectionListener(_listenEndpoint!);
        var manifest = new ContentManifestPacket(Engine.RegistryManager.ExportIdMappings());
        var mods = Engine.ModManager.LoadedMods.Select(mod => mod.Info).ToArray();
        var sessions = new List<DedicatedSession>();
        var accepted = new List<TcpConnection>();
        var clock = Stopwatch.StartNew();
        var deadline = ServerGame.StepSeconds;
        while (true)
        {
            bool shutdown;
            bool paused;
            lock (_gate)
            {
                shutdown = _shutdownRequested;
                paused = PauseRequested;
                if (_reschedule)
                {
                    deadline = clock.Elapsed.TotalSeconds + ServerGame.StepSeconds;
                    _reschedule = false;
                }

                var remaining = deadline - clock.Elapsed.TotalSeconds;
                if (!shutdown && remaining > 0)
                {
                    Monitor.Wait(_gate, (int)Math.Ceiling(remaining * 1000));
                    continue;
                }
            }

            if (shutdown)
                listener.StopAccepting();
            accepted.Clear();
            listener.DrainAccepted(accepted);
            foreach (var connection in accepted)
            {
                var endpoint = new TcpServerConnection(connection);
                var preparation = endpoint.PrepareAsync(manifest, mods, _playerNames);
                sessions.Add(new DedicatedSession(connection, new RemoteSession(endpoint, preparation, _playerNames)));
            }

            RunDedicatedPlayRound(Game, sessions, paused, shutdown, ref _tick);
            if (shutdown)
                break;
            RemoveClosedDedicatedSessions(Game, listener, sessions);
            deadline += ServerGame.StepSeconds;
        }

        var drainStarted = Stopwatch.GetTimestamp();
        while (sessions.Any(entry => !entry.Connection.IsClosed) &&
               Stopwatch.GetElapsedTime(drainStarted) < NetworkLimits.FrameTimeout)
        {
            foreach (var entry in sessions)
                entry.Connection.ThrowIfFaulted();
            Thread.Sleep(1);
        }

        foreach (var entry in sessions)
        {
            entry.Connection.Close("The server is shutting down.");
            entry.Session.Preparation.GetAwaiter().GetResult();
            LeavePlay(Game, ref entry.Player);
            entry.Session.ReleaseNameIfClosed();
            listener.Remove(entry.Connection);
        }

        Game.Destroy();
    }

    /// <summary>Checks Play readiness and admits a ready player without consuming queued input.</summary>
    /// <remarks>On an initial send rejection, the caller must remove the registered player before processing input.</remarks>
    private static bool TryEnterPlay(ServerGame game, RemoteSession session, ref Player? player)
    {
        if (session.GetReadyUsername() is not { } username)
            return false;
        if (player is not null)
            return true;

        var entity = game.SpawnPlayerEntity();
        var joined = game.PlayerManager.Add(username, entity, session);
        player = joined;
        if (!PublishWorldEntry(game, joined))
            return false;
        // Admission can precede a pause, so an empty region needs a boundary even without a simulation tick.
        if (joined.InterestChunks.Count == 0 && !session.TryPublish(new WorldUpdatePacket(game.Tick, [], [], [], [])))
            return false;
        session.EnableCustomPackets();
        return true;
    }

    private static bool PublishWorldEntry(ServerGame game, Player joined)
    {
        var session = joined.Session;
        game.InitializeInterest(joined);
        try
        {
            var starts = new Dictionary<uint, FieldSnapshot?[]>();
            var initial = game.CreateInitial(joined, starts);
            if (!joined.TryPublishWorldEntry(initial, starts))
                return false;
        }
        catch (FrameTooLargeException error)
        {
            session.Disconnect(error.Message);
            return false;
        }

        foreach (var chunk in game.CaptureChunks(joined))
        {
            if (!session.TryPublish(chunk))
                return false;
        }

        return true;
    }

    private static void LeavePlay(ServerGame game, ref Player? player)
    {
        if (player is null)
            return;
        game.PlayerManager.Remove(player);
        player = null;
    }

    internal static void PublishPlayUpdate(ServerGame game, Player player)
    {
        if (player.Session.IsClosing)
            return;

        var entering = player.IsEnteringWorld;
        var chunksChanged = false;
        if (entering)
        {
            if (!PublishWorldEntry(game, player))
                return;
        }
        else
        {
            var interest = game.RefreshInterest(player);
            var hasUnloads = interest.Unloaded.Count != 0;
            chunksChanged = hasUnloads || interest.Loaded.Count != 0;
            if (hasUnloads && !player.Session.TryPublish(new ChunkUnloadPacket(interest.Unloaded)))
                return;
            foreach (var chunk in interest.Loaded)
            {
                if (!player.Session.TryPublish(chunk))
                    return;
            }
        }

        WorldUpdatePacket? update;
        try
        {
            update = game.CreateUpdate(player, player.NextCorrections, entering);
            if (update is null && (entering || chunksChanged))
                update = new WorldUpdatePacket(game.Tick, [], [], [], []);
            if (update is not null && !player.Session.TryPublish(update))
                return;
        }
        catch (FrameTooLargeException error)
        {
            player.Session.Disconnect(error.Message);
            return;
        }

        player.CommitUpdate(update);
        if (update is not null)
            game.RegisterIncrementalChunks(player, update);
    }

    /// <summary>Tracks the accepted connection separately from its current Play player.</summary>
    internal sealed class DedicatedSession(TcpConnection connection, RemoteSession session)
    {
        internal Player? Player;
        internal TcpConnection Connection { get; } = connection;
        internal RemoteSession Session { get; } = session;
    }
}