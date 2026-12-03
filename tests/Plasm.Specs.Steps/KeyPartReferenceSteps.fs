/// A domain of its own for key-part-references.feature: favourites keyed by
/// the two typed ids they join, as RealWorld's are.
namespace Plasm.Specs.KeyPartReferences

open Plasm

type ArticleId = ArticleId of int64
type PersonId = PersonId of int64

[<Table "fav_articles">]
type Article = { Id: ArticleId; Title: string }

[<Table "fav_people">]
type Person = { Id: PersonId; Name: string }

type FavoriteKey = { Article: ArticleId; Person: PersonId }

[<Table "favorites">]
type Favorite = { Id: FavoriteKey }

type ReadingKey =
    { Article: ArticleId
      [<NotReference>]
      Person: PersonId }

[<Table "article_readings">]
type Reading = { Id: ReadingKey }

module Favourites =
    let private built =
        lazy (Model.buildOrFail [] [ typeof<Article>; typeof<Person>; typeof<Favorite>; typeof<Reading> ])

    /// Built when a scenario first asks, so that a model refused fails that
    /// scenario's step rather than every scenario's.
    let model () = built.Force()

/// A NotReference on a key's part that is not a typed id.
module Unmarkable =
    type SlottedKey =
        { [<NotReference>]
          Slot: int
          Article: ArticleId }

    [<Table "slotted">]
    type Slotted = { Id: SlottedKey }

namespace Plasm.Specs

open Reqnroll
open Plasm
open Plasm.Specs.KeyPartReferences

/// Feature: A typed id inside a key of several parts is a reference
[<Binding>]
type KeyPartReferenceSteps(w: World) =

    let repo () = w.Get<Repo> "favouritesRepo"

    let ddlOf (table: string) (ddl: string) =
        let start = ddl.IndexOf $"create table {table} ("
        if start < 0 then failwith $"no create table {table} in:\n{ddl}"
        ddl.Substring(start, ddl.IndexOf(");", start) - start)

    /// The table's foreign keys: in its own text (SQLite), or added after
    /// the tables (PostgreSQL).
    let foreignKeys (table: string) =
        let ddl = w.Get<string> "favouritesDdl"

        Array.append (ddl.Split('\n') |> Array.filter (fun l -> l.StartsWith $"alter table {table} ")) ((ddlOf table ddl).Split('\n'))
        |> Array.filter (fun l -> l.Contains "foreign key")

    let issues () = w.Get<SchemaIssue list> "favouritesIssues"

    [<StepDefinition("the favourites' tables, made by Ddl")>]
    member _.Tables() =
        task {
            let ddl = Repo(Favourites.model (), w.Db.Provider).Ddl()
            let drops = "drop table if exists article_readings, favorites, fav_people, fav_articles;"
            do! w.Db.MakeTables(drops + "\n" + ddl, Favourites.model ())
            w.Set("favouritesRepo", w.Db.RepoWith(model = Favourites.model ()))
        }
        |> unit

    [<StepDefinition("I print the DDL of the favourites model")>]
    member _.Ddl() = w.Set("favouritesDdl", repo().Ddl())

    [<StepDefinition("^(\\w+) has primary key \\((.*)\\)$")>]
    member _.PrimaryKey(table: string, columns: string) =
        let ddl = w.Get<string> "favouritesDdl"
        check ((ddlOf table ddl).Contains $"primary key ({columns})") ddl

    [<StepDefinition("^(\\w+) has a foreign key \\((.*)\\) references (\\w+) \\((.*)\\)$")>]
    member _.ForeignKey(table: string, columns: string, target: string, key: string) =
        let fks = foreignKeys table
        check (fks |> Array.exists (fun l -> l.Contains $"foreign key ({columns}) references {target} ({key})")) $"%A{fks}"

    [<StepDefinition("^(\\w+) has no foreign key over \\((.*)\\)$")>]
    member _.NoForeignKey(table: string, columns: string) =
        let fks = foreignKeys table
        check (fks |> Array.forall (fun l -> not (l.Contains $"foreign key ({columns})"))) $"%A{fks}"

    [<StepDefinition("^the foreign key (\\w+) is dropped$")>]
    member _.Dropped(name: string) =
        w.Db.DropConstraint("favorites", name) |> unit

    [<StepDefinition("I check the favourites model against the database")>]
    member _.Check() =
        task {
            let! r = repo().CheckSchema()
            w.Set("favouritesIssues", ok r)
        }
        |> unit

    [<StepDefinition("^the check reports a missing reference for (\\w+)\\.(.+)$")>]
    member _.Missing(record: string, field: string) =
        check
            (issues () |> List.exists (fun i -> i.Kind = SchemaIssueKind.MissingReference && i.Record = record && i.Field = Some field))
            $"issues: %A{issues ()}"

    [<StepDefinition("^the check reports no missing reference for (\\w+)\\.(.+)$")>]
    member _.NotMissing(record: string, field: string) =
        check
            (issues () |> List.forall (fun i -> not (i.Kind = SchemaIssueKind.MissingReference && i.Record = record && i.Field = Some field)))
            $"issues: %A{issues ()}"

    [<StepDefinition("^the person \"(\\w+)\"$")>]
    member _.Person(name: string) =
        task {
            let! r = repo().Transact(Tx.insert { Person.Id = PersonId 0L; Name = name }: Tx<_, unit>)
            w.Set($"person {name}", (ok r).Id)
        }
        |> unit

    [<StepDefinition("^(\\w+) favourites the article with id (\\d+)$")>]
    member _.Favourite(name: string, article: int64) =
        task {
            let fav = { Favorite.Id = { Article = ArticleId article; Person = w.Get<PersonId> $"person {name}" } }
            let! r = repo().Transact(Tx.insert fav: Tx<_, unit>)

            match r with
            | Ok _ -> failwith "the insert succeeded"
            | Error { Failure = TxFailure.InvalidChanges(_, errors) } -> w.Set("constraintFailure", (Choice1Of2 errors: Choice<FieldError list, DbFailure>))
            | Error { Failure = TxFailure.Failed(DbError.Database f) } -> w.Set("constraintFailure", (Choice2Of2 f: Choice<FieldError list, DbFailure>))
            | Error other -> failwithf "unexpected %A" other
        }
        |> unit

    [<StepDefinition("I list the references the favourites model infers")>]
    member _.References() = w.Set("favouritesReferences", (Favourites.model ()).References)

    member private _.Includes(record: string, field: string, target: string) =
        let refs = w.Get<ModelReference list> "favouritesReferences"
        check (refs |> List.contains { Record = record; Field = field; Target = target }) $"references: %A{refs}"

    [<StepDefinition("^they include (\\w+)\\.(\\S+) to (\\w+)$")>]
    member s.Include(record: string, field: string, target: string) = s.Includes(record, field, target)

    [<StepDefinition("^they include (\\w+)\\.(\\S+) to (\\w+) and (\\w+)\\.(\\S+) to (\\w+)$")>]
    member s.IncludeBoth(r1: string, f1: string, t1: string, r2: string, f2: string, t2: string) =
        s.Includes(r1, f1, t1)
        s.Includes(r2, f2, t2)

    [<StepDefinition("^they include nothing from (\\w+)\\.(\\S+)$")>]
    member _.Excludes(record: string, field: string) =
        let refs = w.Get<ModelReference list> "favouritesReferences"
        check (refs |> List.forall (fun r -> not (r.Record = record && r.Field = field))) $"references: %A{refs}"

    [<StepDefinition("I build a model whose key part Slot, an int, is marked NotReference")>]
    member _.Unmarkable() =
        w.Set("storedBuild", Model.build [] [ typeof<Unmarkable.Slotted>; typeof<Article> ])
