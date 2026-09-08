using System.Text;

namespace Backstory.Ui;

/// <summary>Small JSON fragments the interface writes by hand.</summary>
/// <remarks>
/// The analysis document is serialised by the source generator in
/// <c>Backstory.Domain</c>, as Native AOT requires. This is for the handful of
/// envelopes around it — an error sentence, a heartbeat, a list of project names —
/// where declaring a serialisable type for two fields would be more machinery than the
/// thing it carries.
/// <para>
/// Every value goes through <see cref="Escape"/>. A project path can contain a
/// backslash, a quote or a control character, and an error sentence can quote captured
/// text; concatenating either into JSON unescaped would produce a document the browser
/// cannot parse at best, and one carrying attacker-chosen structure at worst.
/// </para>
/// </remarks>
internal static class JsonText
{
    internal static string Object(string name, string value) =>
        new StringBuilder("{\"").Append(name).Append("\":").Append(Escape(value)).Append('}').ToString();

    /// <summary>Escapes a string into a complete JSON string literal, quotes included.</summary>
    internal static string Escape(string? value)
    {
        if (value is null)
        {
            return "null";
        }

        var builder = new StringBuilder(value.Length + 2);
        builder.Append('"');

        foreach (var c in value)
        {
            switch (c)
            {
                case '"': builder.Append("\\\""); break;
                case '\\': builder.Append("\\\\"); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                case '\b': builder.Append("\\b"); break;
                case '\f': builder.Append("\\f"); break;
                default:
                    if (c < ' ' || c == '\u007f')
                    {
                        builder.Append("\\u").Append(((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(c);
                    }

                    break;
            }
        }

        return builder.Append('"').ToString();
    }
}
