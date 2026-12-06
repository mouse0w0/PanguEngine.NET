namespace PanguEngine.Client.UI;

/// <summary>Displays status messages for an ongoing operation.</summary>
public interface IStatusDisplay
{
    /// <summary>Gets or sets the displayed status message.</summary>
    string Text { get; set; }
}
