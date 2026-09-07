namespace Backstory.Resolution;

/// <summary>The result of looking a file reference up in the index.</summary>
public enum LookupOutcome
{
    /// <summary>Exactly one project file matched best.</summary>
    Found,

    /// <summary>No project file bears that filename - framework or third-party code.</summary>
    NotFound,

    /// <summary>
    /// Two or more project files matched equally well. Backstory refuses to choose
    /// between them.
    /// </summary>
    Ambiguous,
}
