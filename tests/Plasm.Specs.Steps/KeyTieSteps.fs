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

module Ties =
    let private built = lazy (Model.buildOrFail [] [ typeof<Release>; typeof<Step> ])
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

    [<StepDefinition("the releases' tables, made by Ddl")>]
    member _.Tables() =
        task {
            let ddl = Repo(Ties.model (), w.Db.Provider).Ddl()
            do! w.Db.MakeTables("drop table if exists kt_steps, kt_releases;\n" + ddl, Ties.model ())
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

    [<StepDefinition("^the comparison is refused, saying \"(.*)\"$")>]
    member _.Refused(text: string) =
        match w.Get<Result<QueryPlan, TranslationError>> "tiePlan" with
        | Ok p -> failwith $"it was explained: {p.Sql}"
        | Error e -> check ((string e).Contains text) (string e)
