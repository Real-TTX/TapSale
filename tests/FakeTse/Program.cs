using TapSale.Tests.Platform;

// fiskaly SIGN DE for a test server: TapSale__Tse__Address=http://localhost:9290, key "test_key", secret "test_secret". POST /fault?kind=down|slow|none makes trouble.
var app = WebApplication.CreateBuilder(args).Build();
var fake = new FakeTse();
app.MapPost("/fault", (string kind) =>
{
    (fake.IsDown, fake.Delay) = (kind == "down", kind == "slow" ? TimeSpan.FromSeconds(20) : TimeSpan.Zero);
    return Results.Ok();
});
app.Map("/api/v2/{**path}", async (HttpContext http, string path) =>
{
    using var reader = new StreamReader(http.Request.Body);
    var body = await reader.ReadToEndAsync();
    var (status, content, type) = await fake.AnswerAsync(http.Request.Method, path, http.Request.Query["tx_revision"], http.Request.Headers.Authorization, body, http.RequestAborted);
    http.Response.StatusCode = status;
    http.Response.ContentType = type;
    await http.Response.Body.WriteAsync(content);
});
app.Run();
