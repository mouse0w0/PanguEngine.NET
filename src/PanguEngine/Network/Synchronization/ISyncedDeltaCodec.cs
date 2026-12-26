using PanguEngine.Network.Serialization;

namespace PanguEngine.Network.Synchronization;

/// <summary>Encodes changes relative to an earlier synchronized value.</summary>
/// <typeparam name="TValue">The synchronized property type.</typeparam>
/// <remarks>
/// A codec is shared across objects and connections. It must not retain per-object state.
/// Equal inputs must give consistent results because observers can share one encoded change.
/// Whether a value arrives in full or as a delta, it must provide the same baseline for the next
/// change. Lossy codecs must derive that baseline consistently from both original and decoded values.
/// Changes to the baseline must go through the synchronized setter, never through in-place mutation.
/// </remarks>
public interface ISyncedDeltaCodec<TValue>
{
    /// <summary>Captures a stable starting value independent of later property changes.</summary>
    /// <param name="value">The property or decoded value to retain.</param>
    /// <returns>An independent snapshot, or the original value if immutable.</returns>
    /// <remarks>
    /// To detect a return to an initial or settled value, the field's comparer must consider the
    /// snapshot equal to the original value.
    /// </remarks>
    TValue Snapshot(TValue value);

    /// <summary>Determines whether to send a relative change instead of the full value.</summary>
    /// <param name="start">The previous snapshot.</param>
    /// <param name="value">The new authoritative value.</param>
    /// <returns>Whether the change can be encoded by this codec.</returns>
    bool CanEncode(TValue start, TValue value);

    /// <summary>Determines whether this delta needs a full value when the field stops changing.</summary>
    /// <param name="start">The starting snapshot for this observer.</param>
    /// <param name="value">The new authoritative value.</param>
    /// <returns>Whether to request a one-time correction for this delta. The default is false.</returns>
    /// <remarks>
    /// Called only for changes accepted by <see cref="CanEncode"/>. A later change replaces the request.
    /// Otherwise the server sends the full value on the first update with no net change to this field.
    /// The full encoding must preserve the precision required by the field.
    /// </remarks>
    bool NeedsCorrection(TValue start, TValue value) => false;

    /// <summary>Writes one change accepted by <see cref="CanEncode"/>.</summary>
    /// <param name="start">The previous snapshot.</param>
    /// <param name="value">The new authoritative value.</param>
    /// <param name="writer">The destination for the change.</param>
    void WriteDelta(TValue start, TValue value, ref Writer writer);

    /// <summary>Reconstructs one value from the previous network snapshot and a change.</summary>
    /// <param name="start">The previous snapshot, independent of local property assignments.</param>
    /// <param name="reader">The source of the change.</param>
    /// <returns>The reconstructed property value.</returns>
    /// <exception cref="InvalidDataException">The change is invalid for the supplied baseline.</exception>
    TValue ReadDelta(TValue start, ref Reader reader);
}
