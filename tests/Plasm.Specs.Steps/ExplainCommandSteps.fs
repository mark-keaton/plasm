namespace Plasm.Specs

open System.Text.RegularExpressions
open Reqnroll
open Plasm
open Plasm.Specs.LinkedTags

/// Feature: Explain lists every command a read sends
[<Binding>]
type ExplainCommandSteps(w: World) =

    let repo () = w.Get<Repo> "tagRepo"

    let idsWithTags = plasm { for c in tableOf<Card> do select (c.Id, c.Tags) }
    let wholeWithTitles = plasm { for c in tableOf<Card> do select (c, c.Title) }

    let plan () = w.Get<QueryPlan> "explained"

    /// The SQL of each command `read` sends, gathered as Repo.ExplainGuard gathers it.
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

    [<StepDefinition("^I explain the cards' ids with their tags$")>]
    member _.ExplainIds() = w.Set("explained", ok (repo().Explain idsWithTags))

    [<StepDefinition("^I explain the cards, whole, with their titles$")>]
    member _.ExplainWhole() = w.Set("explained", ok (repo().Explain wholeWithTitles))

    [<StepDefinition("^Explain lists the load \"(\\w+)\" of (\\w+)$")>]
    member _.Lists(path: string, target: string) =
        let p = plan ()
        check (p.Loads |> List.exists (fun l -> l.Path = path && l.Target = target)) $"Explain: %A{p}"

    [<StepDefinition("^Explain's own SELECT reads the card's id once$")>]
    member _.KeyOnce() =
        let p = plan ()
        let columns = p.Sql.Substring(0, Regex.Match(p.Sql, "\\sFROM\\s").Index)
        equal 1 (Regex.Matches(columns, "\"id\"").Count) $"the card's id in {p.Sql}"

    [<StepDefinition("^I read the cards' ids with their tags$")>]
    member _.ReadIds() =
        task {
            w.Set("explained", ok (repo().Explain idsWithTags))
            let! r, sent = sending (fun () -> repo().All idsWithTags)
            w.Set("readTags", ok r |> List.map (snd >> List.map (fun (t: Tag) -> t.Name)))
            w.Set("sent", sent)
        }
        |> unit

    [<StepDefinition("^I read the cards, whole, with their titles$")>]
    member _.ReadWhole() =
        task {
            w.Set("explained", ok (repo().Explain wholeWithTitles))
            let! r, sent = sending (fun () -> repo().All wholeWithTitles)
            ok r |> ignore
            w.Set("sent", sent)
        }
        |> unit

    [<StepDefinition("^the read sent Explain's commands, its own SELECT and the load, once each$")>]
    member _.SentExplained() =
        let p = plan ()
        let explained = p.Sql :: [ for l in p.Loads -> l.Sql ]
        equal explained (w.Get<string list> "sent") "the commands sent, against Explain's"

    [<StepDefinition("^the card's tags are \"(\\w+)\" and \"(\\w+)\"$")>]
    member _.Tags(a: string, b: string) =
        equal [ [ a; b ] ] (w.Get<string list list> "readTags" |> List.map List.sort) "the tags read"
