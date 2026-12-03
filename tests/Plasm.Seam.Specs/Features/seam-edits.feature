Feature: An update's request tells a field left out from one sent as null
  A field of a request that a change may leave out is an Edit<'T> in F#
  (Plasm.CSharp): Keep when it is left out, Set when it is given. Null is
  given too: Set None where 'T may be null (an option, `| null`), and Invalid
  on the field where it may not, before F# is called. C# sees the same
  Edit<T>, with a value of T converting to Set and Edit<T>.Keep, the default,
  for a field it leaves out; the seam's C# record takes each Edit last and
  optional, so JSON that leaves a field out gives Keep, through the seam's
  source-generated SeamJson and through MVC's reflection, and JSON's null
  gives Set. An Edit is only given: one in anything returned, one as a
  method's own parameter rather than a request's field, and an Edit of an
  Edit or an option of one stop the seam.

  Background:
    Given the F# data project:
      """
      namespace Shop

      open System.Threading
      open System.Threading.Tasks
      open Plasm.CSharp

      /// PUT /user: each field kept, set, or (Bio) cleared.
      type UserChanges = { Username: Edit<string>; Bio: Edit<string option>; Tags: Edit<string list>; Source: string }

      type Said = { Said: string }

      [<Sealed>]
      type Users() =
          static let say name (edit: Edit<'T>) (show: 'T -> string) =
              match edit with
              | Edit.Keep -> $"{name} kept"
              | Edit.Set value -> $"{name} set {show value}"

          member _.UpdateAsync(changes: UserChanges, cancellationToken: CancellationToken) : Task<RequestResult<Said>> =
              Task.FromResult(
                  RequestResult<Said>(
                      { Said =
                          String.concat
                              ", "
                              [ say "username" changes.Username id
                                say "bio" changes.Bio (function Some b -> b | None -> "none")
                                say "tags" changes.Tags (String.concat " ")
                                $"from {changes.Source}" ] }
                  )
              )
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.Users))]
      """

  Scenario: The C# record takes each Edit last, optional, with its JSON converter
    When the seam is written into the namespace Shop.Api
    Then Views.g.cs declares "public sealed record UserChanges(string Source, [property: JsonConverter(typeof(EditJson<string>))] Edit<string> Username = default, [property: JsonConverter(typeof(EditJson<string>))] Edit<string?> Bio = default, [property: JsonConverter(typeof(EditJson<string[]>))] Edit<string[]> Tags = default);"
    And seam.lock holds
      """
      record UserChanges = Shop.UserChanges, and from C#
        Username: Edit<string>
        Bio: Edit<string?>
        Tags: Edit<string[]>
        Source: string
      """

  Scenario: JSON leaves a field out, sends it as null, or gives it, through SeamJson
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "username kept, bio set none, tags set a b, from web | username set ada, bio kept, tags kept, from web"
      """
      using System.Text.Json;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          static string Say(string json) =>
              new Users(new Shop.Users()).UpdateAsync(JsonSerializer.Deserialize(json, SeamJson.Default.UserChanges)!, default).Result.Value is SaidView s ? s.Said : "not said";

          public static string Run() =>
              Say("""{"source":"web","bio":null,"tags":["a","b"]}""") + " | " + Say("""{"source":"web","username":"ada"}""");
      }
      """

  Scenario: Null for a field that may not be null is Invalid on the field, and F# is not called
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "username is null"
      """
      using System.Text.Json;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run() =>
              new Users(new Shop.Users()).UpdateAsync(JsonSerializer.Deserialize("""{"source":"web","username":null}""", SeamJson.Default.UserChanges)!, default).Result.Value switch
              {
                  Invalid i => $"{i.Problems[0].Field} {i.Problems[0].Message}",
                  var other => $"{other}",
              };
      }
      """

  Scenario: MVC's reflection reads a field left out as Keep, as SeamJson does
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "username kept, bio set hi, tags kept, from web"
      """
      using System.Text.Json;
      using System.Text.Json.Serialization.Metadata;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run()
          {
              // The options MVC's JSON input formatter reads a body with
              // (Microsoft.AspNetCore.Mvc.JsonOptions): the web defaults, by reflection.
              var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
              var changes = JsonSerializer.Deserialize<UserChanges>("""{"source":"web","bio":"hi"}""", options)!;
              return new Users(new Shop.Users()).UpdateAsync(changes, default).Result.Value is SaidView s ? s.Said : "not said";
          }
      }
      """

  Scenario: A C# caller sets a field with its value and keeps one with Edit<T>.Keep or by leaving it out
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "username set ada, bio kept, tags kept, from test | username kept, bio set none, tags set x, from test"
      """
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          static string Say(UserChanges changes) =>
              new Users(new Shop.Users()).UpdateAsync(changes, default).Result.Value is SaidView s ? s.Said : "not said";

          public static string Run() =>
              Say(new UserChanges("test", Username: "ada", Bio: Edit<string?>.Keep)) + " | " + Say(new UserChanges("test", Bio: null, Tags: new[] { "x" }));
      }
      """

  Scenario: The value of a field left out is no value
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "Edit<String> is Keep, the field left out, and has no Value: ask IsGiven first"
      """
      using System;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          public static string Run()
          {
              try { return Edit<string>.Keep.Value; }
              catch (InvalidOperationException e) { return e.Message; }
          }
      }
      """

  Scenario: An Edit in a record a method returns stops the seam
    Given the F# data project:
      """
      namespace Shop

      open Plasm.CSharp

      type Draft = { Title: Edit<string> }

      [<Sealed>]
      type Drafts() =
          member _.Draft() : Draft = { Title = Edit.keep }
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.Drafts))]
      """
    When the seam is written into the namespace Shop.Api
    Then the seam stops with SEAM015: "Shop.Drafts.Draft's result: Shop.Draft holds an Edit (Shop.Draft.Title), and an Edit is only given, a field of a request a change takes"

  Scenario: An Edit as a method's own parameter stops the seam
    Given the F# data project:
      """
      namespace Shop

      open Plasm.CSharp

      [<Sealed>]
      type Drafts() =
          member _.Retitle(title: Edit<string>) : int = 0
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.Drafts))]
      """
    When the seam is written into the namespace Shop.Api
    Then the seam stops with SEAM016: "Shop.Drafts.Retitle's parameter title: an Edit is a field of a request record, where JSON can leave it out; take string, or a record with the Edit"

  Scenario Outline: <shape> stops the seam
    Given the F# data project:
      """
      namespace Shop

      open Plasm.CSharp

      type Changes = { Title: <type> }

      [<Sealed>]
      type Drafts() =
          member _.Change(changes: Changes) : int = 0
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.Drafts))]
      """
    When the seam is written into the namespace Shop.Api
    Then the seam stops with SEAM017: "Shop.Changes.Title: <message>"

    Examples:
      | shape                | type                  | message                                                                                   |
      | An Edit of an Edit   | Edit<Edit<string>>    | an Edit of an Edit says nothing one Edit does not                                          |
      | An option of an Edit | Edit<string> option   | an option of an Edit would be one more way to leave the field out: take the Edit alone      |

  Scenario: Every shape an Edit holds crosses both ways, its C# clean with warnings as errors
    Given the F# data project:
      """
      namespace Shop

      open System.Threading
      open System.Threading.Tasks
      open Plasm.CSharp

      type Line = { Part: string; Quantity: int }
      type Address = { City: string }

      type Changes =
          { Bio: Edit<string option>
            Age: Edit<int option>
            Alias: Edit<string | null>
            Tags: Edit<string list>
            Codes: Edit<string[]>
            Lines: Edit<Line list>
            Home: Edit<Address>
            Work: Edit<Address option> }

      type Said = { Said: string }

      [<Sealed>]
      type People() =
          static let say name (edit: Edit<'T>) (show: 'T -> string) =
              match edit with
              | Edit.Keep -> $"{name} kept"
              | Edit.Set value -> $"{name} {show value}"

          member _.ChangeAsync(changes: Changes, cancellationToken: CancellationToken) : Task<RequestResult<Said>> =
              Task.FromResult(
                  RequestResult<Said>(
                      { Said =
                          String.concat
                              ", "
                              [ say "bio" changes.Bio (function Some b -> b | None -> "none")
                                say "age" changes.Age (function Some a -> string a | None -> "none")
                                say "alias" changes.Alias (function null -> "null" | a -> a)
                                say "tags" changes.Tags (String.concat " ")
                                say "codes" changes.Codes (String.concat " ")
                                say "lines" changes.Lines (List.map (fun l -> $"{l.Quantity} {l.Part}") >> String.concat " ")
                                say "home" changes.Home (fun a -> a.City)
                                say "work" changes.Work (function Some a -> a.City | None -> "none") ] }
                  )
              )
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.People))]
      """
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "bio none, age 7, alias null, tags a b, codes x, lines 2 bolt, home Leeds, work none | bio kept, age kept, alias kept, tags kept, codes kept, lines kept, home kept, work Hull"
      """
      using System.Text.Json;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          static string Say(string json) =>
              new People(new Shop.People()).ChangeAsync(JsonSerializer.Deserialize(json, SeamJson.Default.Changes)!, default).Result.Value is SaidView s ? s.Said : "not said";

          public static string Run() =>
              Say("""{"bio":null,"age":7,"alias":null,"tags":["a","b"],"codes":["x"],"lines":[{"part":"bolt","quantity":2}],"home":{"city":"Leeds"},"work":null}""")
              + " | " + Say("""{"work":{"city":"Hull"}}""");
      }
      """
