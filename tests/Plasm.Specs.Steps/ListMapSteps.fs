namespace Plasm.Specs

open Reqnroll
open Plasm
open Plasm.Specs.LinkedTags

/// Feature: A select can map a list its record owns or links
[<Binding>]
type ListMapSteps(w: World) =

    let repo () = w.Get<Repo> "tagRepo"

    let names =
        plasm {
            for c in tableOf<Card> do
            orderBy c.Id
            select (c.Title, c.Tags |> List.map (fun t -> t.Name))
        }

    [<StepDefinition("^I read each card's title with its tags' names$")>]
    member _.Names() =
        task {
            let! r = repo().All names
            w.Set("mapped", ok r |> List.map (snd >> List.sort))
            w.Set("mappedPlan", ok (repo().Explain names))
        }
        |> unit

    [<StepDefinition("^the card's tag names are \"(\\w+)\" and \"(\\w+)\"$")>]
    member _.TagNames(a: string, b: string) = equal [ [ a; b ] ] (w.Get<string list list> "mapped") "each card's tag names"

    [<StepDefinition("^Explain lists the load \"(\\w+)\", mapped in memory after it$")>]
    member _.MappedLoad(path: string) =
        let p = w.Get<QueryPlan> "mappedPlan"
        check (p.Loads |> List.exists (fun l -> l.Path = path && l.Relationship.Contains "mapped in memory")) $"Explain: %A{p}"

    [<StepDefinition("^I read each card's tags as values with upper-case names$")>]
    member _.Values() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for c in tableOf<Card> do
                        select (c.Tags |> List.map (fun t -> {| Name = t.Name; Upper = t.Name.ToUpperInvariant() |}))
                    }
                )

            w.Set("upper", ok r |> List.collect (List.map (fun t -> t.Upper)) |> List.sort)
        }
        |> unit

    [<StepDefinition("^the card's tags' upper-case names are \"(\\w+)\" and \"(\\w+)\"$")>]
    member _.Upper(a: string, b: string) = equal [ a; b ] (w.Get<string list> "upper") "the upper-case names"

    [<StepDefinition("^I explain a select of each card's tags mapped by a function that (.*)$")>]
    member _.Impure(does: string) =
        let r = repo ()

        let plan =
            match does with
            | "reads a file" ->
                r.Explain(plasm { for c in tableOf<Card> do select (c.Tags |> List.map (fun t -> System.IO.File.ReadAllText t.Name)) })
            | _ ->
                r.Explain(
                    plasm {
                        for c in tableOf<Card> do
                        select (c.Tags |> List.map (fun t -> (r.Count(plasm { for x in tableOf<Tag> do where (x.Name = t.Name) })).Result))
                    }
                )

        w.Set("mapPlan", plan)

    [<StepDefinition("^I explain a select of each card's tags mapped to an anonymous record with a bool field$")>]
    member _.ValueField() =
        w.Set("mapPlan", repo().Explain(plasm { for c in tableOf<Card> do select (c.Tags |> List.map (fun t -> {| Name = t.Name; Short = t.Name.Length < 4 |})) }))

    [<StepDefinition("^I explain a grouped select of each title's tags' names$")>]
    member _.Grouped() =
        let plan =
            repo().Explain(
                plasm {
                    for c in tableOf<Card> do
                    groupBy c.Title
                    select (c.Title, c.Tags |> List.map (fun t -> t.Name))
                }
            )

        w.Set("mapPlan", plan)

    [<StepDefinition("^the select is refused, naming \"(.*)\"$")>]
    member _.Refused(text: string) =
        match w.Get<Result<QueryPlan, TranslationError>> "mapPlan" with
        | Ok p -> failwith $"it was explained: {p.Sql}"
        | Error e -> check ((string e).Contains text) (string e)
