namespace PanguEngine.UI.Styling;

/// <summary>Specifies how a style declaration obtains the property's computed value.</summary>
public readonly record struct StyleKeyword
{
    private readonly byte _kind;

    private StyleKeyword(byte kind) => _kind = kind;

    /// <summary>Use the initial value.</summary>
    public static StyleKeyword Initial => default;

    /// <summary>Use the nearest compatible ancestor's computed value.</summary>
    public static StyleKeyword Inherit => new(1);

    /// <summary>Inherit for inheritable properties and use the initial value otherwise.</summary>
    public static StyleKeyword Unset => new(2);

    public override string ToString() => _kind switch
    {
        1 => nameof(Inherit),
        2 => nameof(Unset),
        _ => nameof(Initial)
    };
}