using Silk.NET.Maths;

namespace PanguEngine.Desktop.Sdl;

/// <summary>Tracks per-window mouse motion and file drop batches across SDL events.</summary>
internal sealed class SdlWindowEventState
{
    private readonly List<string> _dropPaths = [];
    private bool _relativeMode;

    /// <summary>Gets the last absolute or accumulated mouse position in window coordinates.</summary>
    internal Vector2D<float> MousePosition { get; private set; }

    /// <summary>Starts accumulating relative motion from the supplied position.</summary>
    internal void EnterRelativeMode(Vector2D<float> position)
    {
        MousePosition = position;
        _relativeMode = true;
    }

    /// <summary>Resumes absolute motion at the supplied window position.</summary>
    internal void ExitRelativeMode(Vector2D<float> position)
    {
        MousePosition = position;
        _relativeMode = false;
    }

    /// <summary>Updates and returns the mouse position using the current motion mode.</summary>
    internal Vector2D<float> ApplyMouseMotion(float x, float y, float xrel, float yrel)
    {
        MousePosition = _relativeMode
            ? new Vector2D<float>(MousePosition.X + xrel, MousePosition.Y + yrel)
            : new Vector2D<float>(x, y);
        return MousePosition;
    }

    /// <summary>Starts a new drop, discarding any incomplete batch.</summary>
    internal void BeginDrop() => _dropPaths.Clear();

    /// <summary>Appends a file to the current drop in arrival order.</summary>
    internal void AddDropFile(string path) => _dropPaths.Add(path);

    /// <summary>Returns the files in the completed drop and clears the batch.</summary>
    internal string[] CompleteDrop()
    {
        var paths = _dropPaths.ToArray();
        _dropPaths.Clear();
        return paths;
    }
}