Feature: An application answers HTTP its own way, a missing answer a build error
  ToHttp's statuses fit a new API, not an existing contract: RealWorld wants
  invalid input 422 with {"errors": {field: [message]}}, a taken name 409 and
  someone else's article 403. The application names, once in Seam.cs, a class
  of its own that answers each case, [assembly: SeamHttp(typeof(...))]. In a
  web project the seam writes IHttpAnswers, a static-abstract interface of
  eight answers (Found, Added, Changed, Answered, and Missing, Invalid,
  Refused, Stale, each given the case itself), and SeamHttpDefault, today's
  answers, to delegate to; each ToHttp it writes then calls the class, so a
  missing answer is a build error and nothing is looked up at run time. Each
  ToHttp also takes a success of its own per call (an envelope the API
  wraps its value in), its failures still the class's or the default's. A
  refusal's codes are constants (ArticleRefusalCodes.NotAuthor). ToHttp's
  IResult serves a minimal API and an MVC action alike. seam.lock records
  only that the application answers, and which class: `http answers`, format
  2, the lowest version that can read it. An application that names no class
  is answered and locked as before.

  Background:
    Given the F# data project:
      """
      namespace Shop

      open System.Threading
      open System.Threading.Tasks
      open Plasm
      open Plasm.CSharp

      type ArticleRefusal =
          | NotAuthor
          | Locked

          member r.Message =
              match r with
              | NotAuthor -> "only its author changes an article"
              | Locked -> "the article is locked"

      type Article = { Slug: string; Title: string }

      type ArticleChanges = { Title: Edit<string> }

      [<Sealed>]
      type Articles() =
          /// "mine" changes; the other slugs each answer one case.
          member _.UpdateAsync(slug: string, changes: ArticleChanges, cancellationToken: CancellationToken) : Task<ChangeResult<Article, ArticleRefusal>> =
              let title = changes.Title |> Edit.orKeep "Old"

              Task.FromResult(
                  match slug with
                  | "theirs" -> ChangeResult<Article, ArticleRefusal>(NotAuthor)
                  | "locked" -> ChangeResult<Article, ArticleRefusal>(Locked)
                  | "missing" -> ChangeResult<Article, ArticleRefusal>({ What = "Article" }: Missing)
                  | "old" -> ChangeResult<Article, ArticleRefusal>({ What = "Article"; Key = [| "old" |] }: Stale)
                  | _ when title = "" -> ChangeResult<Article, ArticleRefusal>(Invalid.field "title" "can not be blank")
                  | _ when title = "Taken" ->
                      ChangeResult<Article, ArticleRefusal>(
                          Invalid.ofErrors [ { Field = "Title"; Message = "has already been taken"; Kind = FieldErrorKind.UniqueConstraint "articles_title_key" } ]
                      )
                  | _ -> ChangeResult<Article, ArticleRefusal>({ Slug = slug; Title = title })
              )

          member _.ArticleAsync(slug: string, cancellationToken: CancellationToken) : Task<FindResult<Article>> =
              Task.FromResult(
                  if slug = "mine" then FindResult<Article>({ Slug = "mine"; Title = "Old" })
                  else FindResult<Article>({ What = "Article" }: Missing)
              )
      """

  Rule: The application's class answers every ToHttp, over a minimal API and an MVC action alike

    Background:
      Given Seam.cs:
        """
        using Plasm.CSharp;

        [assembly: SeamData(typeof(Shop.Articles))]
        [assembly: SeamHttp(typeof(Shop.Api.RealWorld))]
        """

    Scenario: RealWorld's answers: an envelope, 422 with its errors, a taken title 409, someone else's article 403
      When the seam is written into the namespace Shop.Api, as a web project
      Then the host, run, prints "minimal mine 200 {"article":{"slug":"mine","title":"New"}} | minimal kept 200 {"article":{"slug":"mine","title":"Old"}} | minimal blank 422 {"errors":{"title":["can not be blank"]}} | minimal null 422 {"errors":{"title":["can\u0027t be blank"]}} | minimal taken 409 {"errors":{"title":["is already taken"]}} | minimal theirs 403  | minimal locked 422 {"code":"Locked","message":"the article is locked"} | minimal missing 404 {"what":"Article"} | minimal old 409 {"what":"Article","key":["old"]} | mvc mine 200 {"article":{"slug":"mine","title":"New"}} | mvc kept 200 {"article":{"slug":"mine","title":"Old"}} | mvc blank 422 {"errors":{"title":["can not be blank"]}} | mvc null 422 {"errors":{"title":["can\u0027t be blank"]}} | mvc taken 409 {"errors":{"title":["is already taken"]}} | mvc theirs 403  | mvc locked 422 {"code":"Locked","message":"the article is locked"} | mvc missing 404 {"what":"Article"} | mvc old 409 {"what":"Article","key":["old"]} | found 200 {"slug":"mine","title":"Old"}"
        """
        using System.Net.Http;
        using System.Text;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.Mvc;
        using Microsoft.AspNetCore.TestHost;
        using Microsoft.Extensions.DependencyInjection;
        using Plasm.CSharp;

        namespace Shop.Api;

        /// RealWorld's envelope and its errors' body, in its own JSON context.
        public sealed record ArticleEnvelope(ArticleView Article);
        public sealed record Errors(Dictionary<string, string[]> errors);

        [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
        [JsonSerializable(typeof(ArticleEnvelope))]
        [JsonSerializable(typeof(Errors))]
        internal partial class RealWorldJson : JsonSerializerContext;

        /// RealWorld's answers; the rest Plasm's.
        public sealed class RealWorld : IHttpAnswers
        {
            public static IResult Found<T>(T value) where T : notnull => SeamHttpDefault.Found(value);
            public static IResult Added<T>(T value, string location) where T : notnull => SeamHttpDefault.Added(value, location);
            public static IResult Changed<T>(T value) where T : notnull => SeamHttpDefault.Changed(value);
            public static IResult Answered<T>(T value) where T : notnull => SeamHttpDefault.Answered(value);
            public static IResult Missing(Missing missing) => SeamHttpDefault.Missing(missing);
            public static IResult Stale(Stale stale) => SeamHttpDefault.Stale(stale);

            public static IResult Invalid(Invalid invalid) =>
                Results.Json(
                    // A null, RealWorld's words for it.
                    new Errors(invalid.Problems.GroupBy(p => p.Field).ToDictionary(g => g.Key, g => g.Select(p => p.Kind == ProblemKind.Null ? "can't be blank" : p.Message).ToArray())),
                    RealWorldJson.Default.Errors,
                    statusCode: invalid.Problems.Any(p => p.Kind == ProblemKind.Taken) ? 409 : 422);

            public static IResult Refused(Refused refused) => refused.Code switch
            {
                ArticleRefusalCodes.NotAuthor => Results.StatusCode(403),
                _ => SeamHttpDefault.Refused(refused),
            };
        }

        [ApiController]
        [Route("mvc/articles")]
        public sealed class ArticlesController(Articles articles) : ControllerBase
        {
            [HttpPut("{slug}")]
            public Task<IResult> Update(string slug, ArticleChanges changes, CancellationToken ct) =>
                articles.UpdateAsync(slug, changes, ct).ToHttp(a => Results.Json(new ArticleEnvelope(a), RealWorldJson.Default.ArticleEnvelope));
        }

        public static class Host
        {
            public static string Run() => RunAsync().GetAwaiter().GetResult();

            static async Task<string> RunAsync()
            {
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton(new Articles(new Shop.Articles()));
                builder.Services.AddControllers().AddApplicationPart(typeof(Host).Assembly);
                await using var app = builder.Build();
                app.MapPut("/minimal/articles/{slug}", (string slug, ArticleChanges changes, Articles articles, CancellationToken ct) =>
                    articles.UpdateAsync(slug, changes, ct).ToHttp(a => Results.Json(new ArticleEnvelope(a), RealWorldJson.Default.ArticleEnvelope)));
                app.MapGet("/minimal/articles/{slug}", (string slug, Articles articles, CancellationToken ct) => articles.ArticleAsync(slug, ct).ToHttp());
                app.MapControllers();
                await app.StartAsync();
                var client = app.GetTestClient();
                var said = new List<string>();
                foreach (var way in new[] { "minimal", "mvc" })
                    foreach (var (name, slug, body) in new[]
                    {
                        ("mine", "mine", """{"title":"New"}"""), ("kept", "mine", "{}"), ("blank", "mine", """{"title":""}"""), ("null", "mine", """{"title":null}"""),
                        ("taken", "mine", """{"title":"Taken"}"""), ("theirs", "theirs", "{}"), ("locked", "locked", "{}"),
                        ("missing", "missing", "{}"), ("old", "old", "{}"),
                    })
                    {
                        var answer = await client.PutAsync($"/{way}/articles/{slug}", new StringContent(body, Encoding.UTF8, "application/json"));
                        said.Add($"{way} {name} {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
                    }
                var found = await client.GetAsync("/minimal/articles/mine");
                said.Add($"found {(int)found.StatusCode} {await found.Content.ReadAsStringAsync()}");
                await app.StopAsync();
                return string.Join(" | ", said);
            }
        }
        """

    Scenario: The class is named in seam.lock, a format-2 lock, and its statuses are not
      When the seam is written into the namespace Shop.Api, as a web project
      Then seam.lock is format 2
      And seam.lock holds
        """
        http answers Shop.Api.RealWorld
        """
      And seam.lock does not hold "http ChangeResult"

    Scenario: A class that leaves an answer out does not build
      When the seam is written into the namespace Shop.Api, as a web project
      Then the C# with the host stops with CS0535 at Host.cs(6,33): "'RealWorld' does not implement interface member 'IHttpAnswers.Stale(Stale)'"
        """
        using Microsoft.AspNetCore.Http;
        using Plasm.CSharp;

        namespace Shop.Api;

        public sealed class RealWorld : IHttpAnswers
        {
            public static IResult Found<T>(T value) where T : notnull => SeamHttpDefault.Found(value);
            public static IResult Added<T>(T value, string location) where T : notnull => SeamHttpDefault.Added(value, location);
            public static IResult Changed<T>(T value) where T : notnull => SeamHttpDefault.Changed(value);
            public static IResult Answered<T>(T value) where T : notnull => SeamHttpDefault.Answered(value);
            public static IResult Missing(Missing missing) => SeamHttpDefault.Missing(missing);
            public static IResult Invalid(Invalid invalid) => SeamHttpDefault.Invalid(invalid);
            public static IResult Refused(Refused refused) => SeamHttpDefault.Refused(refused);
        }
        """

    Scenario: A project that is not a web project cannot name a class to answer HTTP
      When the seam is written into the namespace Shop.Api
      Then the seam stops with SEAM018: "SeamHttp names Shop.Api.RealWorld, but this project is not a web project, and the seam writes no HTTP in it"

  Rule: An application that names no class is answered as before, and may give a success of its own

    Background:
      Given Seam.cs:
        """
        using Plasm.CSharp;

        [assembly: SeamData(typeof(Shop.Articles))]
        """

    Scenario: Without a class, the statuses and the lock are as they were
      When the seam is written into the namespace Shop.Api, as a web project
      Then SeamHttp.g.cs does not declare "IHttpAnswers"
      And seam.lock is format 1
      And seam.lock holds
        """
        http ChangeResult
          value 200
          Missing 404
          Refused 422
          Stale 409
          Invalid 400
        """

    Scenario: A success of its own per call, the failures the default's
      When the seam is written into the namespace Shop.Api, as a web project
      Then the host, run, prints "mine 200 {"article":{"slug":"mine","title":"New"}} | blank 400 {"problems":[{"field":"title","message":"can not be blank","kind":"rule"}]} | theirs 422 {"code":"NotAuthor","message":"only its author changes an article"}"
        """
        using System.Net.Http;
        using System.Text;
        using System.Text.Json;
        using System.Text.Json.Serialization;
        using Microsoft.AspNetCore.Builder;
        using Microsoft.AspNetCore.Hosting;
        using Microsoft.AspNetCore.Http;
        using Microsoft.AspNetCore.TestHost;
        using Microsoft.Extensions.DependencyInjection;
        using Plasm.CSharp;

        namespace Shop.Api;

        public sealed record ArticleEnvelope(ArticleView Article);

        [JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
        [JsonSerializable(typeof(ArticleEnvelope))]
        internal partial class EnvelopeJson : JsonSerializerContext;

        public static class Host
        {
            public static string Run() => RunAsync().GetAwaiter().GetResult();

            static async Task<string> RunAsync()
            {
                var builder = WebApplication.CreateBuilder();
                builder.WebHost.UseTestServer();
                builder.Services.AddSingleton(new Articles(new Shop.Articles()));
                await using var app = builder.Build();
                app.MapPut("/articles/{slug}", (string slug, ArticleChanges changes, Articles articles, CancellationToken ct) =>
                    articles.UpdateAsync(slug, changes, ct).ToHttp(a => Results.Json(new ArticleEnvelope(a), EnvelopeJson.Default.ArticleEnvelope)));
                await app.StartAsync();
                var client = app.GetTestClient();
                var said = new List<string>();
                foreach (var (slug, body) in new[] { ("mine", """{"title":"New"}"""), ("mine", """{"title":""}"""), ("theirs", "{}") })
                {
                    var answer = await client.PutAsync($"/articles/{slug}", new StringContent(body, Encoding.UTF8, "application/json"));
                    said.Add($"{(body.Contains("\"\"") ? "blank" : slug)} {(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
                }
                await app.StopAsync();
                return string.Join(" | ", said);
            }
        }
        """

  Rule: A refusal's codes are constants, in any project

    Scenario: Each case of a refusal union is a constant of its codes' class
      Given Seam.cs:
        """
        using Plasm.CSharp;

        [assembly: SeamData(typeof(Shop.Articles))]
        """
      When the seam is written into the namespace Shop.Api
      Then Views.g.cs declares "public static class ArticleRefusalCodes"
      And Views.g.cs declares "    public const string NotAuthor = "NotAuthor";"
      And Views.g.cs declares "    public const string Locked = "Locked";"
