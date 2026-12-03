Feature: Each problem of Invalid says its kind, for C# to switch on
  Invalid's problems are each a field, why, and what kind of problem it is:
  Taken, a value another record has already (a unique field the database
  refused); MissingReference, a record named that does not exist (a reference
  the database refused); Rule, any other rule or check broken, the domain's own
  check among them. C# switches on the kind, never on the message, so a
  duplicate can be answered otherwise than a blank (a 409 where a 422 is
  the rest), and rewording a message changes no answer. Its JSON is the
  kind's name in camel case.

  Background:
    Given the F# data project:
      """
      namespace Shop

      open System.Threading
      open System.Threading.Tasks
      open Plasm
      open Plasm.CSharp

      type Account = { Name: string }

      [<Sealed>]
      type Accounts() =
          /// As Outcome.added reads them: a blank name is the rules', and
          /// "Ada", whom the database has already, a unique field's refusal.
          member _.RegisterAsync(name: string, cancellationToken: CancellationToken) : Task<AddResult<Account>> =
              Task.FromResult(
                  if name = "" then
                      AddResult<Account>(Invalid.field "name" "is blank")
                  elif name = "Ada" then
                      AddResult<Account>(
                          Invalid.ofErrors
                              [ { Field = "Name"
                                  Message = "has already been taken"
                                  Kind = FieldErrorKind.UniqueConstraint "accounts_name_key" } ]
                      )
                  else
                      AddResult<Account>({ Name = name })
              )
      """
    And Seam.cs:
      """
      using Plasm.CSharp;

      [assembly: SeamData(typeof(Shop.Accounts))]
      """

  Scenario: A duplicate is Taken and a blank breaks a Rule, and C# tells them apart by the kind
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "name taken; name invalid: is blank; added Grace"
      """
      using System.Linq;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          static string Say(AddResult<AccountView> outcome) => outcome switch
          {
              AccountView a => $"added {a.Name}",
              Invalid i => string.Join(", ", i.Problems.Select(p => p.Kind switch
              {
                  ProblemKind.Taken => $"{p.Field} taken",
                  ProblemKind.MissingReference => $"{p.Field} names nothing",
                  _ => $"{p.Field} invalid: {p.Message}",
              })),
          };

          public static string Run()
          {
              var accounts = new Accounts(new Shop.Accounts());
              return string.Join("; ",
                  Say(accounts.RegisterAsync("Ada", default).Result),
                  Say(accounts.RegisterAsync("", default).Result),
                  Say(accounts.RegisterAsync("Grace", default).Result));
          }
      }
      """

  Scenario: The JSON of a problem says its kind
    When the seam is written into the namespace Shop.Api
    Then the host, run, prints "{"problems":[{"field":"name","message":"is already taken","kind":"taken"}]} {"problems":[{"field":"name","message":"is blank","kind":"rule"}]}"
      """
      using System.Text.Json;
      using Plasm.CSharp;

      namespace Shop.Api;

      public static class Host
      {
          static string Json(AddResult<AccountView> outcome) =>
              outcome.Value is Invalid i ? JsonSerializer.Serialize(i, SeamJson.Default.Invalid) : "not invalid";

          public static string Run()
          {
              var accounts = new Accounts(new Shop.Accounts());
              return Json(accounts.RegisterAsync("Ada", default).Result) + " " + Json(accounts.RegisterAsync("", default).Result);
          }
      }
      """
