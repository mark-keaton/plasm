/// A domain of its own for key-ties.feature: releases keyed by a project and
/// a number, and their steps keyed by the release and a number.
namespace Plasm.Specs.KeyTies

open System
open Plasm

/// A typed id no record is keyed by: a part of a key, and no reference.
type ProjectId = ProjectId of Guid

type ReleaseKey = { Project: ProjectId; Number: int }

/// A value of several columns that is not a key.
type Span = { Opens: int; Closes: int }

[<Table "kt_releases">]
type Release =
    { Id: ReleaseKey
      Name: string
      Window: Span
      Follows: ReleaseKey option }

type StepKey = { Release: ReleaseKey; Position: int }

[<Table "kt_steps">]
type Step = { Id: StepKey; Title: string }

type AccountKey = { Tenant: int; Code: string }

[<Table "kt_accounts">]
type Account = { Id: AccountKey; Name: string }

type InvoiceKey = { Tenant: int; Serial: int }

/// Refers to its account by two columns, one of them a part of its own key:
/// tied by two equalities, never by the model.
[<Table "kt_invoices">]
type Invoice = { Id: InvoiceKey; AccountCode: string; Amount: int }

module Ties =
    let private built =
        lazy (Model.buildOrFail [] [ typeof<Release>; typeof<Step>; typeof<Account>; typeof<Invoice> ])
    let model () = built.Force()

    /// The projects by name: one Guid each, the same for the whole run.
    let projects =
        Map.ofList [ "core", ProjectId(Guid "0b1e5c1e-0000-4000-8000-000000000001"); "web", ProjectId(Guid "0b1e5c1e-0000-4000-8000-000000000002") ]

namespace Plasm.Specs

open System.Text.RegularExpressions
open Reqnroll
open Plasm
open Plasm.Specs.KeyTies

/// Feature: A key of several parts ties rows as a key of one does
[<Binding>]
type KeyTieSteps(w: World) =

    let repo () = w.Get<Repo> "tiesRepo"

    let key (text: string) : ReleaseKey =
        match text.Split '#' with
        | [| p; n |] -> { Project = Ties.projects.[p]; Number = int n }
        | _ -> failwith $"not a key: {text}"

    let quoted (text: string) = [ for m in Regex.Matches(text, "\"([^\"]+)\"") -> m.Groups.[1].Value ]

    let insert (x: 'T) =
        task {
            let! r = repo().Transact(Tx.insert x: Tx<_, unit>)
            ok r |> ignore
        }

    /// Each name with what was loaded for it, in the feature's words.
    let listed (rows: (string * string list) list) =
        rows |> List.map (fun (n, xs) -> n + ": " + (if xs.IsEmpty then "none" else String.concat ", " xs))

    [<StepDefinition("the releases' tables, made by Ddl")>]
    member _.Tables() =
        task {
            let ddl = Repo(Ties.model (), w.Db.Provider).Ddl()
            do! w.Db.MakeTables("drop table if exists kt_invoices, kt_accounts, kt_steps, kt_releases;\n" + ddl, Ties.model ())
            w.Set("tiesRepo", w.Db.RepoWith(model = Ties.model ()))
        }
        |> unit

    [<StepDefinition("^the releases (\\w+#\\d+) \"(.*)\", (\\w+#\\d+) \"(.*)\" following (\\w+#\\d+), and (\\w+#\\d+) \"(.*)\"$")>]
    member _.Releases(a: string, an: string, b: string, bn: string, follows: string, c: string, cn: string) =
        task {
            let release k name f = { Release.Id = key k; Name = name; Window = { Opens = 1; Closes = 2 }; Follows = f }
            do! insert (release a an None)
            do! insert (release b bn (Some(key follows)))
            do! insert (release c cn None)
        }
        |> unit

    [<StepDefinition("^the steps (\\w+#\\d+ \\d+ \".*)$")>]
    member _.Steps(steps: string) =
        task {
            for m in Regex.Matches(steps, "(\\w+#\\d+) (\\d+) \"([^\"]+)\"") do
                do! insert { Step.Id = { Release = key m.Groups.[1].Value; Position = int m.Groups.[2].Value }; Title = m.Groups.[3].Value }
        }
        |> unit

    [<StepDefinition("^I read the names of the releases with a step titled \"(.*)\", through Step\\.Id\\.Release in exists$")>]
    member _.WithStep(title: string) =
        task {
            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        where (exists (plasm { for s in tableOf<Step> do where (s.Id.Release = r.Id && s.Title = title) }))
                        orderBy r.Name
                        select r.Name
                    }
                )

            w.Set("tieNames", ok r)
        }
        |> unit

    [<StepDefinition("^I read the names of the releases following \"(.*)\", through Release\\.Follows = Some Release\\.Id in exists$")>]
    member _.Following(name: string) =
        task {
            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        where (exists (plasm { for p in tableOf<Release> do where (r.Follows = Some p.Id && p.Name = name) }))
                        orderBy r.Name
                        select r.Name
                    }
                )

            w.Set("tieNames", ok r)
        }
        |> unit

    [<StepDefinition("^the release names are (.*)$")>]
    member _.Names(names: string) = equal (quoted names) (w.Get<string list> "tieNames") "the names"

    [<StepDefinition("^I join the steps to the releases on Step\\.Id\\.Release = Release\\.Id$")>]
    member _.Join() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for s in tableOf<Step> do
                        join r in tableOf<Release> on (s.Id.Release = r.Id)
                        select (r.Name, s.Title)
                    }
                )

            w.Set("tiePairs", ok r |> List.map (fun (n, t) -> $"{n} {t}") |> List.sort)
        }
        |> unit

    [<StepDefinition("^the pairs are (.*)$")>]
    member _.Pairs(pairs: string) = equal (quoted pairs) (w.Get<string list> "tiePairs") "the pairs"

    [<StepDefinition("^I read the releases with the window of another release$")>]
    member _.SameWindow() =
        let plan =
            Repo(Ties.model (), w.Db.Provider).Explain(
                plasm {
                    for r in tableOf<Release> do
                    where (exists (plasm { for p in tableOf<Release> do where (p.Window = r.Window && p.Name <> r.Name) }))
                }
            )

        w.Set("tiePlan", plan)

    // -- A whole key selected and grouped by ----------------------------------

    member private _.Shown(k: ReleaseKey) =
        let p = Ties.projects |> Map.findKey (fun _ v -> v = k.Project)
        $"{p}#{k.Number}"

    [<StepDefinition("^I select the keys of the releases named \"(.*)\" and \"(.*)\"$")>]
    member this.SelectKeys(a: string, b: string) =
        task {
            let! r = repo().All(plasm { for r in tableOf<Release> do where (r.Name = a || r.Name = b); orderBy r.Name; select r.Id })
            w.Set("tieKeys", ok r |> List.map this.Shown)
        }
        |> unit

    [<StepDefinition("^the keys selected are (.*)$")>]
    member _.KeysSelected(expected: string) =
        equal (expected.Replace(" and ", ", ").Split(", ") |> List.ofArray) (w.Get<string list> "tieKeys") "the keys"

    [<StepDefinition("^I count the steps grouped by Step\\.Id\\.Release$")>]
    member this.Count() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for s in tableOf<Step> do
                        groupBy s.Id.Release
                        select (s.Id.Release, Agg.count ())
                    }
                )

            w.Set("tieCounts", ok r |> List.map (fun (k, n) -> $"{this.Shown k}: {n}") |> List.sort)
        }
        |> unit

    [<StepDefinition("^the releases' step counts are (.*)$")>]
    member _.Counts(expected: string) = equal (quoted expected) (w.Get<string list> "tieCounts") "the counts"

    [<StepDefinition("^I explain the windows of the releases, selected$")>]
    member _.Windows() =
        w.Set("tiePlan", Repo(Ties.model (), w.Db.Provider).Explain(plasm { for r in tableOf<Release> do select r.Window }))

    [<StepDefinition("^the comparison is refused, saying \"(.*)\"$")>]
    member _.Refused(text: string) =
        match w.Get<Result<QueryPlan, TranslationError>> "tiePlan" with
        | Ok p -> failwith $"it was explained: {p.Sql}"
        | Error e -> check ((string e).Contains text) (string e)

    // -- A load's tie ----------------------------------------------------------

    [<StepDefinition("^I read the releases with their steps, loaded through Step\\.Id\\.Release$")>]
    member _.Loaded() =
        task {
            w.MarkCommands()

            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        orderBy r.Name
                        let! steps = plasm { for s in tableOf<Step> do where (s.Id.Release = r.Id); orderBy s.Id.Position }
                        return {| Release = r; Steps = steps |}
                    }
                )

            w.Set("tieLoaded", ok r |> List.map (fun x -> x.Release.Name, x.Steps |> List.map (fun s -> s.Title)) |> listed)
        }
        |> unit

    [<StepDefinition("^I read the releases with their last step, loaded through Step\\.Id\\.Release$")>]
    member _.Last() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        orderBy r.Name
                        let! steps = plasm { for s in tableOf<Step> do where (s.Id.Release = r.Id); orderByDescending s.Id.Position; take 1 }
                        return {| Release = r; Steps = steps |}
                    }
                )

            w.Set("tieLoaded", ok r |> List.map (fun x -> x.Release.Name, x.Steps |> List.map (fun s -> s.Title)) |> listed)
        }
        |> unit

    [<StepDefinition("^I read the releases with the titles of their steps, selected through Step\\.Id\\.Release$")>]
    member _.Titles() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        orderBy r.Name
                        let! titles = plasm { for s in tableOf<Step> do where (s.Id.Release = r.Id); orderBy s.Id.Position; select s.Title }
                        return {| Release = r; Titles = titles |}
                    }
                )

            w.Set("tieLoaded", ok r |> List.map (fun x -> x.Release.Name, x.Titles) |> listed)
        }
        |> unit

    [<StepDefinition("^the releases' steps are (.*)$")>]
    member _.StepsAre(expected: string) = equal (quoted expected) (w.Get<string list> "tieLoaded") "each release's steps"

    [<StepDefinition("^the steps were read in one command, sending one list for each part of the release's key$")>]
    member _.OneCommand() =
        let steps = w.CommandsSinceMark |> List.filter (fun c -> c.Sql.Contains "\"kt_steps\"")
        equal 1 steps.Length $"commands reading steps: %A{steps}"
        equal 2 steps.Head.Parameters.Length $"the steps' parameters: {steps.Head.Sql}"

    [<StepDefinition("^I read the releases with the releases following them, loaded through Release\\.Follows = Some Release\\.Id$")>]
    member _.Followers() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        orderBy r.Name
                        let! next = plasm { for n in tableOf<Release> do where (n.Follows = Some r.Id); orderBy n.Name; select n.Name }
                        return {| Release = r; Next = next |}
                    }
                )

            w.Set("tieLoaded", ok r |> List.map (fun x -> x.Release.Name, x.Next) |> listed)
        }
        |> unit

    [<StepDefinition("^the releases' followers are (.*)$")>]
    member _.FollowersAre(expected: string) = equal (quoted expected) (w.Get<string list> "tieLoaded") "each release's followers"

    [<StepDefinition("^I read the releases with the release each follows, by referredBy$")>]
    member _.Followed() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for r in tableOf<Release> do
                        orderBy r.Name
                        let! previous = referredBy<Release> r
                        return {| Release = r; Previous = previous |}
                    }
                )

            w.Set("tieLoaded", ok r |> List.map (fun x -> x.Release.Name, x.Previous |> Option.map (fun (p: Release) -> p.Name) |> Option.toList) |> listed)
        }
        |> unit

    [<StepDefinition("^the releases followed are (.*)$")>]
    member _.FollowedAre(expected: string) = equal (quoted expected) (w.Get<string list> "tieLoaded") "the release each follows"

    [<StepDefinition("^I read the steps with their release, by referredBy$")>]
    member _.StepReleases() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for s in tableOf<Step> do
                        orderBy s.Id.Position
                        let! release = referredBy<Release> s
                        return {| Step = s; Release = release |}
                    }
                )

            let rows =
                ok r
                |> List.map (fun x -> (match x.Release with Some r -> r.Name | None -> "none"), x.Step.Id.Position, x.Step.Title)
                |> List.sort
                |> List.map (fun (n, _, t) -> $"{t}: {n}")

            w.Set("tieLoaded", rows)
        }
        |> unit

    [<StepDefinition("^the steps' releases are (.*)$")>]
    member _.StepReleasesAre(expected: string) = equal (quoted expected) (w.Get<string list> "tieLoaded") "each step's release"

    [<StepDefinition("^the accounts (\\d+) \"(\\w+)\", (\\d+) \"(\\w+)\" and (\\d+) \"(\\w+)\"$")>]
    member _.Accounts(t1: int, c1: string, t2: int, c2: string, t3: int, c3: string) =
        task {
            for t, c in [ t1, c1; t2, c2; t3, c3 ] do
                do! insert { Account.Id = { Tenant = t; Code = c }; Name = $"{t} {c}" }
        }
        |> unit

    [<StepDefinition("^the invoices (.*)$")>]
    member _.Invoices(text: string) =
        task {
            for m in Regex.Matches(text, "(\\d+)/(\\d+) of \"(\\w+)\"") do
                do! insert { Invoice.Id = { Tenant = int m.Groups.[1].Value; Serial = int m.Groups.[2].Value }; AccountCode = m.Groups.[3].Value; Amount = 10 }
        }
        |> unit

    [<StepDefinition("^I read the accounts with their invoices, tied by Invoice\\.Id\\.Tenant = Account\\.Id\\.Tenant and Invoice\\.AccountCode = Account\\.Id\\.Code$")>]
    member _.AccountInvoices() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for a in tableOf<Account> do
                        orderBy a.Name
                        let! invoices =
                            plasm {
                                for i in tableOf<Invoice> do
                                where (i.Id.Tenant = a.Id.Tenant && i.AccountCode = a.Id.Code)
                                orderBy i.Id.Serial
                                select i.Id.Serial
                            }
                        return {| Account = a; Invoices = invoices |}
                    }
                )

            w.Set("tieLoaded", ok r |> List.map (fun x -> x.Account.Name, x.Invoices |> List.map string) |> listed)
        }
        |> unit

    [<StepDefinition("^the accounts' invoices are (.*)$")>]
    member _.AccountInvoicesAre(expected: string) = equal (quoted expected) (w.Get<string list> "tieLoaded") "each account's invoices"

    [<StepDefinition("^I explain the releases with their steps, loaded through Step\\.Id\\.Release$")>]
    member _.ExplainLoad() =
        let plan =
            repo().Explain(
                plasm {
                    for r in tableOf<Release> do
                    let! steps = plasm { for s in tableOf<Step> do where (s.Id.Release = r.Id) }
                    return {| Release = r; Steps = steps |}
                }
            )

        w.Set("tiePlan", plan)

    [<StepDefinition("^the load reads kt_steps where its project and number are among the rows of two lists$")>]
    member _.ExplainedLoad() =
        match w.Get<Result<QueryPlan, TranslationError>> "tiePlan" with
        | Error e -> failwith (string e)
        | Ok p ->
            let sql = (p.Loads |> List.head).Sql
            let where = sql.Substring(sql.IndexOf "WHERE")
            check (sql.Contains "FROM \"kt_steps\"" && where.Contains "\"project\"" && where.Contains "\"number\"" && where.Contains "@p1" && not (where.Contains "@p2")) sql

    [<StepDefinition("^I explain the releases with the releases of the same window, loaded through Release\\.Window$")>]
    member _.SameWindowLoad() =
        let plan =
            repo().Explain(
                plasm {
                    for r in tableOf<Release> do
                    let! same = plasm { for p in tableOf<Release> do where (p.Window = r.Window) }
                    return {| Release = r; Same = same |}
                }
            )

        w.Set("tiePlan", plan)

    // -- build-query.feature: pageEach over a key of several parts ------------

    [<StepDefinition("^I read the steps, last first, one of each value of Step\\.Id\\.Release$")>]
    member _.PageEachRelease() =
        task {
            let steps =
                plasm { for s in tableOf<Step> do orderByDescending s.Id.Position }
                |> BuildQuery.pageEach <@ fun s -> s.Id.Release @> 0 1

            let! r = repo().All steps
            let! releases = repo().All(Query.from (tableOf<Release>))
            let names = ok releases |> List.map (fun r -> r.Id, r.Name) |> Map.ofList
            w.Set("tieLoaded", ok r |> List.map (fun s -> $"{names.[s.Id.Release]}: {s.Title}") |> List.sort)
        }
        |> unit

    [<StepDefinition("^the steps read are (.*)$")>]
    member _.StepsRead(expected: string) = equal (quoted expected) (w.Get<string list> "tieLoaded") "the steps read"
