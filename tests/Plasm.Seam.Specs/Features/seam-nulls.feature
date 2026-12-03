Feature: Nothing null crosses into F# where its type says it cannot be null
  JSON can say null where C#'s binding does not look: an element of an array
  (`"tagList": ["ok", null]`), or a field of a record inside a list. An F#
  `string[]` says its elements are never null, so the seam checks what C#
  gives before F# is called: each field and element its F# type does not let
  be null, through arrays, lists, options and records, at any depth. A null
  there is Invalid on its path (`tagList[1]`, `lines[1].part`), of its own
  kind (ProblemKind.Null), when the method's outcome has an Invalid case, and an
  ArgumentException naming the path when it has none. F# is not called. What
  F# lets be null (`string[] | null`, an option) may be null.

  Background:
    Given the F# data project:
      """
      namespace Shop

      open System.Threading
      open System.Threading.Tasks
      open Plasm.CSharp

      type Line = { Part: string; Quantity: int }

      type NewArticle = { Title: string; TagList: string[] | null; Lines: Line list; Note: string option; Aliases: (string | null)[] }

      type Article = { Title: string; Tags: int; Parts: string list; Aliases: int }

      [<Sealed>]
      type Articles() =
          /// Fails if a null reaches it where its types say none can.
          static let seen (a: NewArticle) =
              let isNull' (x: obj) = obj.ReferenceEquals(x, null)
              let tags = match a.TagList with | null -> [||] | tags -> tags

              if isNull' a.Title || tags |> Array.exists (fun t -> isNull' t) || a.Lines |> List.exists (fun l -> isNull' l || isNull' l.Part) then
                  failwith "F# was given a null its types do not allow"

              { Title = a.Title; Tags = tags.Length; Parts = a.Lines |> List.map (fun l -> l.Part); Aliases = a.Aliases.Length }

          member _.AddAsync(article: NewArticle, cancellationToken: CancellationToken) : Task<AddResult<Article>> =
              Task.FromResult(AddResult<Article>(seen article))

          member _.Tagged(tags: string[]) : FindResult<Article> =
              FindResult<Article>(seen { Title = "tagged"; TagList = tags; Lines = []; Note = None; Aliases = [||] })

          member _.Retitled(title: string, tags: string[]) : FindResult<Article> =
              FindResult<Article>(seen { Title = title; TagList = tags; Lines = []; Note = None; Aliases = [||] })
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.Articles))]
      """

  Scenario: A null element of an array is Invalid on that element, and F# is not called
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "invalid tagList[1] is null (Null)"
      """
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run() =>
              new Articles(new Shop.Articles()).AddAsync(new NewArticle("Hello", ["ok", null!], [], null, []), default).Result switch
              {
                  ArticleView a => $"added {a.Title}",
                  Invalid i => $"invalid {i.Problems[0].Field} {i.Problems[0].Message} ({i.Problems[0].Kind})",
              };
      }
      """

  Scenario: A null field of a record in a list is Invalid on its path
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "invalid lines[1].part is null (Null)"
      """
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run() =>
              new Articles(new Shop.Articles()).AddAsync(new NewArticle("Hello", null, [new LineView("bolt", 1), new LineView(null!, 2)], null, []), default).Result switch
              {
                  ArticleView a => $"added {a.Title}",
                  Invalid i => $"invalid {i.Problems[0].Field} {i.Problems[0].Message} ({i.Problems[0].Kind})",
              };
      }
      """

  Scenario: JSON with a null in a list of strings is Invalid, read as an endpoint reads its body
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "{"problems":[{"field":"tagList[1]","message":"is null","kind":"null"}]}"
      """
      using System.Text.Json;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run()
          {
              var body = JsonSerializer.Deserialize("""{"title":"Hello","tagList":["ok",null],"lines":[],"note":null,"aliases":[]}""", SeamJson.Default.NewArticle)!;
              return new Articles(new Shop.Articles()).AddAsync(body, default).Result.Value is Invalid i
                  ? JsonSerializer.Serialize(i, SeamJson.Default.Invalid)
                  : "added";
          }
      }
      """

  Scenario: What F# lets be null may be null: an array that may be null, and elements that may be
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "added Hello, 0 tags, bolt, 2 aliases"
      """
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run() =>
              new Articles(new Shop.Articles()).AddAsync(new NewArticle("Hello", null, [new LineView("bolt", 1)], null, ["hi", null]), default).Result switch
              {
                  ArticleView a => $"added {a.Title}, {a.Tags} tags, {string.Join(" ", a.Parts)}, {a.Aliases} aliases",
                  Invalid i => $"invalid {i.Problems[0].Field}",
              };
      }
      """

  Scenario: A method whose outcome has no Invalid throws ArgumentException naming the path
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "tags[0] is null"
      """
      using System;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run()
          {
              try { new Articles(new Shop.Articles()).Tagged([null!]); return "called"; }
              catch (ArgumentException e) { return e.Message.Split(',')[0]; }
          }
      }
      """

  Scenario: Each parameter is checked, in order
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "title is null; tags[1] is null; called"
      """
      using System;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          static string Call(string title, string[] tags)
          {
              try { new Articles(new Shop.Articles()).Retitled(title, tags); return "called"; }
              catch (ArgumentException e) { return e.Message.Split(',')[0]; }
          }

          public static string Run() =>
              string.Join("; ", Call(null!, [null!]), Call("t", ["a", null!]), Call("t", ["a"]));
      }
      """
