using System.Text.Json;
using TapSale.Localization;
using TapSale.Services;

namespace TapSale.Api;

/// <summary>The bodies and answers of both APIs: the records of the domain, errors as <c>{ error, message, field? }</c>.</summary>
internal static class ApiResults
{
    /// <summary>A JSON body of these calls: 100 sales with 500 lines each stay below it.</summary>
    public const int MaxBody = 8 * 1024 * 1024;

    public static readonly JsonSerializerOptions Json = RecordFormat.Options;

    public static IResult Ok<T>(T value, int status = StatusCodes.Status200OK) => Results.Json(value, Json, "application/json; charset=utf-8", status);

    public static IResult Error(int status, string error, string message, string? field = null) => Ok(new ApiError { Error = error, Message = message, Field = field }, status);

    public static IResult BadBody(string? message = null) => Error(StatusCodes.Status400BadRequest, "invalid_body", message ?? Text.T("Api.InvalidBody"));

    public static IResult Of(Problem problem) => Error(problem.Kind switch
    {
        ProblemKind.NotFound => StatusCodes.Status404NotFound,
        ProblemKind.Forbidden => StatusCodes.Status403Forbidden,
        ProblemKind.Conflict => StatusCodes.Status409Conflict,
        ProblemKind.TooLarge => StatusCodes.Status413PayloadTooLarge,
        ProblemKind.StorageFull => StatusCodes.Status507InsufficientStorage,
        _ => StatusCodes.Status422UnprocessableEntity,
    }, problem.Code, problem.Message, problem.Field);

    /// <summary>200 with the value, or the problem.</summary>
    public static IResult Of<T>(Outcome<T> outcome, bool created = false)
        => outcome.Ok ? Ok(outcome.Value, created && outcome.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK) : Of(outcome.Problem!);

    /// <summary>204, or the problem.</summary>
    public static IResult Of(Outcome<Done> outcome) => outcome.Ok ? Results.NoContent() : Of(outcome.Problem!);

    /// <summary>Reads the body as a record and runs the call; a body that is none answers 400 <c>invalid_body</c>.</summary>
    public static async Task<IResult> WithAsync<T>(HttpContext http, Func<T, Task<IResult>> call)
        where T : class
    {
        T? body;
        try
        {
            body = await http.Request.ReadFromJsonAsync<T>(Json, http.RequestAborted);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException or FormatException)
        {
            return BadBody();
        }
        catch (BadHttpRequestException ex)
        {
            return ex.StatusCode == StatusCodes.Status413PayloadTooLarge ? Error(StatusCodes.Status413PayloadTooLarge, "too_large", Text.T("Api.TooLarge")) : BadBody();
        }

        return body is null ? BadBody() : await call(body);
    }

    /// <summary>A picture: kept by the browser for good (a new one has a new address), for this person only, never run as anything else.</summary>
    public static async Task<IResult> PictureAsync(HttpContext http, ListService lists, long personId, Guid id)
    {
        if (await lists.OpenPictureAsync(personId, id, http.RequestAborted) is not { } picture)
        {
            return Of(Problem.NotFound());
        }

        http.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.Stream(picture.Content, picture.Type);
    }
}
