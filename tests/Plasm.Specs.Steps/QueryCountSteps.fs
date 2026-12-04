namespace Plasm.Specs

open Reqnroll
open Plasm
open Plasm.Specs.KeyPartReferences

/// Feature: A query can count what another query finds, in the same command
[<Binding>]
type QueryCountSteps(w: World) =

    let repo () = w.Get<Repo> "referredRepo"

    let counted =
        plasm {
            for a in tableOf<Article> do
            orderBy a.Title
            select (a.Title, count (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) }))
        }

    /// The SQL of each command `read` sends.
    let sending (read: unit -> System.Threading.Tasks.Task<'r>) =
        task {
            let sent = System.Collections.Generic.List<string>()
            Activities.capturing <- true
            let outer = Activities.capture.Value
            Activities.capture.Value <- sent

            try
                let! r = read ()
                return r, List.ofSeq sent
            finally
                Activities.capture.Value <- outer
        }

    [<StepDefinition("^I read each article's title with its favourites' count$")>]
    member _.Counted() =
        task {
            let! r, sent = sending (fun () -> repo().All counted)
            w.Set("counts", ok r)
            w.Set("countSent", sent)
        }
        |> unit

    [<StepDefinition("^the counts are \"(.*)\" (\\d+) and \"(.*)\" (\\d+)$")>]
    member _.Counts(a: string, n: int64, b: string, m: int64) =
        equal [ a, n; b, m ] (w.Get<(string * int64) list> "counts") "each title with its count"

    [<StepDefinition("^\"(.*)\" counts (\\d+)$")>]
    member _.CountOf(title: string, n: int64) =
        equal (Some n) (w.Get<(string * int64) list> "counts" |> List.tryFind (fst >> (=) title) |> Option.map snd) $"{title}'s count"

    [<StepDefinition("^the read sent one command$")>]
    member _.OneCommand() = equal 1 (w.Get<string list> "countSent").Length "the commands sent"

    [<StepDefinition("^Explain's SELECT counts in a subquery$")>]
    member _.Explained() =
        let p = ok (repo().Explain counted)
        check (p.Sql.Contains "(SELECT COUNT(*)") p.Sql
        equal [] p.Loads "loads"

    [<StepDefinition("^I read the titles of the articles with at least (\\d+) favourite$")>]
    member _.AtLeast(n: int64) =
        task {
            let! r =
                repo().All(
                    plasm {
                        for a in tableOf<Article> do
                        where (count (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) }) >= n)
                        select a.Title
                    }
                )

            w.Set("favourited", ok r)
        }
        |> unit

    [<StepDefinition("^I read the titles of the articles, the most favourited first$")>]
    member _.Ordered() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for a in tableOf<Article> do
                        orderByDescending (count (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) }))
                        thenBy a.Title
                        select a.Title
                    }
                )

            w.Set("favourited", ok r)
        }
        |> unit

    [<StepDefinition("^the titles in order are \"(.*)\" and \"(.*)\"$")>]
    member _.InOrder(a: string, b: string) = equal [ a; b ] (w.Get<string list> "favourited") "the titles, in order"

    [<StepDefinition("^I explain a count of the favourites ordered by person$")>]
    member _.ExplainOrdered() =
        let q =
            plasm {
                for a in tableOf<Article> do
                select (a.Title, count (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id); orderBy f.Id.Person }))
            }

        w.Set("countExplain", repo().Explain q)

    [<StepDefinition("^the count is refused, saying \"(.*)\"$")>]
    member _.Refused(text: string) =
        match w.Get<Result<QueryPlan, TranslationError>> "countExplain" with
        | Ok p -> failwith $"it was explained: {p.Sql}"
        | Error e -> check ((string e).Contains text) (string e)
