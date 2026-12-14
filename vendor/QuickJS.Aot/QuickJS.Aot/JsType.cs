namespace QuickJS.Aot;

/// <summary>Coarse type of a JS value, one step above <c>typeof</c>.</summary>
public enum JsType
{
    Undefined = 0,
    Null = 1,
    Bool = 2,
    Int = 3,
    Float = 4,
    String = 5,
    Symbol = 6,
    Object = 7,
    Function = 8,
    BigInt = 9,
    Exception = 10,
    Other = 11,
}

/// <summary>A JavaScript exception surfaced to .NET, with the error's message, name and stack when available.</summary>
public sealed class JsException : Exception
{
    public JsException(string message, string? name = null, string? stack = null) : base(message)
    {
        Name = name ?? "Error";
        JsStack = stack;
    }

    /// <summary>The JS error's <c>name</c> (Error, TypeError, ...).</summary>
    public string Name { get; }

    /// <summary>The JS stack trace text, if the thrown value had one.</summary>
    public string? JsStack { get; }

    public override string ToString() => JsStack is null ? $"{Name}: {Message}" : $"{Name}: {Message}\n{JsStack}";
}
