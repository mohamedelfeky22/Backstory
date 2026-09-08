using System.Text;

namespace Backstory.Ui;

/// <summary>What a handler answers with, before anything HTTP happens to it.</summary>
/// <remarks>
/// The same rule the rest of the codebase follows — inner layers return values and let
/// delivery decide what they mean to a user — applied one layer further out. A handler
/// that writes to an <c>HttpListenerResponse</c> can only be exercised by binding a
/// socket, and the test project is banned from opening one. So the handlers compute an
/// answer and <see cref="Router"/> puts it on the wire.
/// <para>
/// This is what makes "a case from another project is a 404" and "the analysis document
/// validates against its published schema" assertions rather than intentions.
/// </para>
/// </remarks>
public readonly record struct HandlerResponse
{
    public required int Status { get; init; }

    /// <summary>Empty when there is no body, which is how a 204 is expressed.</summary>
    public required string ContentType { get; init; }

    public required byte[] Body { get; init; }

    /// <summary>The body as text. For tests and for nothing else.</summary>
    public string Text => Encoding.UTF8.GetString(Body);

    public static HandlerResponse Json(int status, byte[] utf8Json) => new()
    {
        Status = status,
        ContentType = "application/json; charset=utf-8",
        Body = utf8Json,
    };

    public static HandlerResponse Json(int status, string json) =>
        Json(status, Encoding.UTF8.GetBytes(json));

    /// <summary>
    /// A failure a developer can act on.
    /// </summary>
    /// <remarks>
    /// A sentence, never a stack trace and never a raw exception message. The product
    /// exists to read stack traces; producing one of its own on a screen would be both
    /// unhelpful and a way to leak a path the caller had no business knowing.
    /// </remarks>
    public static HandlerResponse Error(int status, string sentence) =>
        Json(status, JsonText.Object("error", sentence));

    public static HandlerResponse Empty(int status) => new()
    {
        Status = status,
        ContentType = string.Empty,
        Body = [],
    };
}
