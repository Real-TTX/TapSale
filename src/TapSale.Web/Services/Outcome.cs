using TapSale.Localization;

namespace TapSale.Services;

/// <summary>Why the business layer does not do something.</summary>
public enum ProblemKind
{
    /// <summary>It does not exist, or the person may not know that it does.</summary>
    NotFound,

    /// <summary>The person sees it, but their role is not enough.</summary>
    Forbidden,

    /// <summary>It does not fit what is there (<see cref="Problem.Code"/> says what).</summary>
    Conflict,

    /// <summary>A value cannot be taken (<see cref="Problem.Field"/>).</summary>
    Invalid,

    TooLarge,

    /// <summary>The space of the account is full.</summary>
    StorageFull,
}

/// <summary>A refusal: its kind, the code of the app API, a sentence in the language of the request, the field it is about.</summary>
public sealed record Problem(ProblemKind Kind, string Code, string Message, string? Field = null)
{
    public static Problem NotFound(string what = "Api.NotFound") => new(ProblemKind.NotFound, "not_found", Text.T(what));

    public static Problem Forbidden() => new(ProblemKind.Forbidden, "forbidden", Text.T("Api.Forbidden"));

    public static Problem Conflict(string code, string text) => new(ProblemKind.Conflict, code, Text.T(text));

    public static Problem Invalid(string field, string text, params object[] args) => new(ProblemKind.Invalid, "invalid", Text.T(text, args), field);
}

/// <summary>What came of a call: a value, or a <see cref="Problem"/>. <paramref name="Created"/>: it was not there before (201).</summary>
public sealed record Outcome<T>(T? Value, Problem? Problem = null, bool Created = false)
{
    public bool Ok => Problem is null;

    public static implicit operator Outcome<T>(T value) => new(value);

    public static implicit operator Outcome<T>(Problem problem) => new(default, problem);
}

/// <summary>Nothing to answer but that it was done.</summary>
public sealed record Done
{
    public static readonly Done It = new();
}
