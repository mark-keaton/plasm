namespace Plasm.Specs

open Reqnroll
open Plasm
open Plasm.Specs.ValueReferences

/// Feature: A load is tied through what exists reads, a value's field among them
[<Binding>]
type ValueFieldLoadSteps(w: World) =

    let repo () = w.Get<Repo> "citiesRepo"
    let city (name: string) = w.Get<City> $"city {name}"

    [<StepDefinition("^the cities \"(\\w+)\", \"(\\w+)\" and \"(\\w+)\", and people at home in them, made by Ddl$")>]
    member _.Tables(a: string, b: string, c: string) =
        task {
            let ddl = Repo(ValueReferences.model, w.Db.Provider).Ddl()
            do! w.Db.MakeTables("drop table if exists people, cities;\n" + ddl, ValueReferences.model)
            w.Set("citiesRepo", w.Db.RepoWith(model = ValueReferences.model))

            for name in [ a; b; c ] do
                let! r = repo().Transact(Tx.insert { City.Id = CityId 0L; Name = name }: Tx<_, unit>)
                w.Set($"city {name}", ok r)
        }
        |> unit

    [<StepDefinition("^Ada and Grace live in \"(\\w+)\", and Alan in \"(\\w+)\"$")>]
    member _.People(first: string, second: string) =
        task {
            for street, at in [ "1 Ada Way", first; "2 Grace Row", first; "3 Alan Road", second ] do
                let home = { Street = street; City = (city at).Id; Near = None }
                let! r = repo().Transact(Tx.insert { Person.Id = PersonId 0L; Home = home; Work = None }: Tx<_, unit>)
                ok r |> ignore
        }
        |> unit

    [<StepDefinition("^I read the cities with their people, loaded through Person\\.Home\\.City$")>]
    member _.Loaded() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for c in tableOf<City> do
                        let! people = plasm { for p in tableOf<Person> do where (p.Home.City = c.Id) }
                        return {| City = c; People = people |}
                    }
                )

            w.Set("residents", ok r |> List.map (fun x -> x.City.Name, x.People.Length) |> Map.ofList)
        }
        |> unit

    [<StepDefinition("^\"(\\w+)\" has (\\d+) people, \"(\\w+)\" (\\d+) and \"(\\w+)\" none$")>]
    member _.Residents(a: string, n: int, b: string, m: int, c: string) =
        equal (Map.ofList [ a, n; b, m; c, 0 ]) (w.Get<Map<string, int>> "residents") "each city's people"

    [<StepDefinition("^I read the names of the cities someone lives in, through Person\\.Home\\.City in exists$")>]
    member _.Exists() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for c in tableOf<City> do
                        where (exists (plasm { for p in tableOf<Person> do where (p.Home.City = c.Id) }))
                        orderBy c.Name
                        select c.Name
                    }
                )

            w.Set("lived", ok r)
        }
        |> unit

    [<StepDefinition("^the city names are \"(\\w+)\" and \"(\\w+)\"$")>]
    member _.Names(a: string, b: string) = equal [ a; b ] (w.Get<string list> "lived") "the names"

    [<StepDefinition("^I explain the releases with their steps, loaded through Step\\.Id\\.Release$")>]
    member _.Composite() =
        let model = Plasm.Specs.CompositeReferences.Schemas.model
        let r = Repo(model, w.Db.Provider)

        let plan =
            r.Explain(
                plasm {
                    for x in tableOf<Plasm.Specs.CompositeReferences.Release> do
                    let! steps = plasm { for s in tableOf<Plasm.Specs.CompositeReferences.Step> do where (s.Id.Release = x.Id) }
                    return {| Release = x; Steps = steps |}
                }
            )

        w.Set("compositePlan", plan)

    [<StepDefinition("^the load is refused, saying \"(.*)\"$")>]
    member _.Refused(text: string) =
        match w.Get<Result<QueryPlan, TranslationError>> "compositePlan" with
        | Ok p -> failwith $"it was explained: {p.Sql}"
        | Error e -> check ((string e).Contains text) (string e)
