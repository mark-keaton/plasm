// The host's own answers: invalid input 422 with {"errors": ...}, a taken
// value 409; the rest Plasm's. Its bodies are in its own JSON context.
using System.Text.Json;
using System.Text.Json.Serialization;
using Plasm.CSharp;

namespace Shop.Web;

public sealed record Envelope(OrderView Order);

public sealed record Errors(Dictionary<string, string[]> errors);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Envelope))]
[JsonSerializable(typeof(Errors))]
internal partial class WebJson : JsonSerializerContext;

public sealed class Answers : IHttpAnswers
{
    public static IResult Found<T>(T value) where T : notnull => SeamHttpDefault.Found(value);
    public static IResult Added<T>(T value, string location) where T : notnull => SeamHttpDefault.Added(value, location);
    public static IResult Changed<T>(T value) where T : notnull => SeamHttpDefault.Changed(value);
    public static IResult Answered<T>(T value) where T : notnull => SeamHttpDefault.Answered(value);
    public static IResult Missing(Missing missing) => SeamHttpDefault.Missing(missing);
    public static IResult Refused(Refused refused) => SeamHttpDefault.Refused(refused);
    public static IResult Stale(Stale stale) => SeamHttpDefault.Stale(stale);

    public static IResult Invalid(Invalid invalid) =>
        Results.Json(
            new Errors(invalid.Problems.GroupBy(p => p.Field).ToDictionary(g => g.Key, g => g.Select(p => p.Message).ToArray())),
            WebJson.Default.Errors,
            statusCode: invalid.Problems.Any(p => p.Kind == ProblemKind.Taken) ? 409 : 422);
}
