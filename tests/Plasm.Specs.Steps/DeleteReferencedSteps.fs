/// The favourites' domain with comments, for delete-referenced.feature: an
/// article that comments and favourites refer to.
namespace Plasm.Specs.DeleteReferenced

open Plasm
open Plasm.Specs.KeyPartReferences

type CommentId = CommentId of int64

[<Table "article_comments">]
type Comment = { Id: CommentId; Article: ArticleId; Body: string }

type LabelId = LabelId of int64
type CardId = CardId of int64

[<Table "board_labels">]
type Label = { Id: LabelId; Name: string }

/// A card linked to shared labels: a linked list, through card_labels.
[<Table "board_cards">]
type Card =
    { Id: CardId
      Title: string
      [<JoinTable "card_labels">]
      Labels: Label list }

module Referred =
    let private built =
        lazy (Model.buildOrFail [] [ typeof<Article>; typeof<Person>; typeof<Favorite>; typeof<Reading>; typeof<Comment>; typeof<Card>; typeof<Label> ])

    let model () = built.Force()

namespace Plasm.Specs

open Reqnroll
open Plasm
open Plasm.CSharp
open Plasm.Specs.KeyPartReferences
open Plasm.Specs.DeleteReferenced

/// Feature: A delete that other records still refer to says which, as a value
[<Binding>]
type DeleteReferencedSteps(w: World) =

    let repo () = w.Get<Repo> "referredRepo"
    let article (title: string) = w.Get<Article> $"article {title}"

    /// What a delete came to: the field errors it failed with, or what else.
    let refused (r: Result<'T, TransactionError<unit>>) : Choice<FieldError list, string> =
        match r with
        | Error { Failure = TxFailure.InvalidChanges(_, errors) } -> Choice1Of2 errors
        | Error other -> Choice2Of2 $"failed otherwise: %A{other.Failure}"
        | Ok _ -> Choice2Of2 "it was deleted"

    let count (table: string) = w.Db.Scalar<int64>($"select count(*) from {table}", [])

    [<StepDefinition("the favourites' tables, with comments, made by Ddl")>]
    member _.Tables() =
        task {
            let ddl = Repo(Referred.model (), w.Db.Provider).Ddl()
            let drops = "drop table if exists card_labels, board_cards, board_labels, article_comments, article_readings, favorites, fav_people, fav_articles;"
            do! w.Db.MakeTables(drops + "\n" + ddl, Referred.model ())
            w.Set("referredRepo", w.Db.RepoWith(model = Referred.model ()))
        }
        |> unit

    [<StepDefinition("^the article \"(.*)\"$")>]
    member _.Article(title: string) =
        task {
            let! r = repo().Transact(Tx.insert { Article.Id = ArticleId 0L; Title = title }: Tx<_, unit>)
            w.Set($"article {title}", ok r)
        }
        |> unit

    [<StepDefinition("^a comment on \"(.*)\"$")>]
    member _.Comment(title: string) =
        task {
            let! r = repo().Transact(Tx.insert { Comment.Id = CommentId 0L; Article = (article title).Id; Body = "first" }: Tx<_, unit>)
            ok r |> ignore
        }
        |> unit

    [<StepDefinition("^(\\w+) favourites \"(.*)\"$")>]
    member _.Favourite(name: string, title: string) =
        task {
            let! p = repo().Transact(Tx.insert { Person.Id = PersonId 0L; Name = name }: Tx<_, unit>)
            let fav = { Favorite.Id = { Article = (article title).Id; Person = (ok p).Id } }
            let! r = repo().Transact(Tx.insert fav: Tx<_, unit>)
            ok r |> ignore
        }
        |> unit

    [<StepDefinition("^I delete the article \"(.*)\"$")>]
    member _.Delete(title: string) =
        task {
            let! r = repo().Transact(Tx.delete (article title): Tx<_, unit>)
            w.Set("referredDelete", refused r)
        }
        |> unit

    [<StepDefinition("^I delete every article in one bulk delete$")>]
    member _.BulkDelete() =
        task {
            let! r = repo().Transact(Tx.execute (Bulk.delete (plasm { for a in tableOf<Article> do where (a.Title <> "") })): Tx<_, unit>)
            w.Set("referredDelete", refused r)
        }
        |> unit

    [<StepDefinition("^I delete the article \"(.*)\" after its comments and favourites, in one transaction$")>]
    member _.DeleteAfter(title: string) =
        task {
            let a = article title

            let tx: Tx<Article, unit> =
                transaction {
                    let! _ = Tx.execute (Bulk.delete (plasm { for c in tableOf<Comment> do where (c.Article = a.Id) }))
                    let! _ = Tx.execute (Bulk.delete (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) }))
                    return! Tx.delete a
                }

            let! r = repo().Transact tx
            ok r |> ignore
        }
        |> unit

    [<StepDefinition("^the delete is refused as still referred to by (\\S+)$")>]
    member _.Refused(field: string) =
        match w.Get<Choice<FieldError list, string>> "referredDelete" with
        | Choice1Of2 errors ->
            // That field alone: PostgreSQL names the constraint, and SQLite
            // the table and columns, here.
            check
                (errors.Length = 1
                 && errors
                 |> List.exists (fun e ->
                     e.Field = field
                     && (string e.Kind).StartsWith "Referenced"
                     && e.Message.StartsWith $"{field} still refers to this "
                     && e.Message.EndsWith ": delete them first, in the same transaction"))
                $"the errors are %A{errors}"
        | Choice2Of2 other -> failwith $"the delete was not refused as referred to: {other}"

    [<StepDefinition("^a card \"(.*)\" linked to the label \"(.*)\"$")>]
    member _.LinkedCard(title: string, name: string) =
        task {
            let! l = repo().Transact(Tx.insert { Label.Id = LabelId 0L; Name = name }: Tx<_, unit>)
            let label = ok l
            w.Set($"label {name}", label)
            let! c = repo().Transact(Tx.insert { Card.Id = CardId 0L; Title = title; Labels = [ label ] }: Tx<_, unit>)
            ok c |> ignore
        }
        |> unit

    [<StepDefinition("^I delete the label \"(.*)\"$")>]
    member _.DeleteLabel(name: string) =
        task {
            let! r = repo().Transact(Tx.delete (w.Get<Label> $"label {name}"): Tx<_, unit>)
            w.Set("referredDelete", refused r)
        }
        |> unit

    [<StepDefinition("^the label \"(.*)\" is still there$")>]
    member _.LabelStill(name: string) =
        task {
            let! n = count "board_labels"
            equal 1L n "labels"
        }
        |> unit

    [<StepDefinition("^a trigger on the articles$")>]
    member _.Trigger() =
        w.Db.Exec "create trigger fav_articles_seen after delete on fav_articles begin select 1; end" |> unit

    [<StepDefinition("^the delete is refused as still referred to by each of (.*)$")>]
    member _.RefusedByEach(fields: string) =
        let wanted = fields.Replace(" and ", ", ").Split(", ") |> Set.ofArray

        match w.Get<Choice<FieldError list, string>> "referredDelete" with
        | Choice1Of2 errors ->
            equal wanted (errors |> List.map (fun e -> e.Field) |> Set.ofList) "the fields named"
            check (errors |> List.forall (fun e -> (string e.Kind).StartsWith "Referenced")) $"the errors are %A{errors}"
        | Choice2Of2 other -> failwith $"the delete was not refused as referred to: {other}"

    [<StepDefinition("^the article \"(.*)\" is still there$")>]
    member _.Still(title: string) =
        task {
            let! n = count "fav_articles"
            equal 1L n "articles"
        }
        |> unit

    [<StepDefinition("^no article, comment or favourite is left$")>]
    member _.NoneLeft() =
        task {
            let! a = count "fav_articles"
            let! c = count "article_comments"
            let! f = count "favorites"
            equal (0L, 0L, 0L) (a, c, f) "articles, comments, favourites"
        }
        |> unit

    [<StepDefinition("^C# deletes the article \"(.*)\"$")>]
    member _.CSharpDeletes(title: string) =
        task {
            let a = article title
            let! r = repo().Transact(Tx.delete a: Tx<_, unit>)
            w.Set("referredCSharp", (Outcome.added r).Value)
        }
        |> unit

    [<StepDefinition("^C# is given Invalid on \"(.*)\", of the kind (\\w+), saying \"(.*)\"$")>]
    member _.CSharpGiven(field: string, kind: string, message: string) =
        match w.Get<obj> "referredCSharp" with
        | :? Invalid as i ->
            check
                (i.Problems |> Array.exists (fun p -> p.Field = field && string p.Kind = kind && p.Message = message))
                $"the problems are %A{i.Problems}"
        | other -> failwith $"C# is given {other}"

    // -- key-part-loads.feature -------------------------------------------------

    [<StepDefinition("^I read the articles with their favourites, loaded through Favorite\\.Id\\.Article$")>]
    member _.Loaded() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for a in tableOf<Article> do
                        let! favourites = plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) }
                        return {| Article = a; Favourites = favourites |}
                    }
                )

            let people = ok (repo().All(plasm { for p in tableOf<Person> do select p })).Result |> List.map (fun p -> p.Id, p.Name) |> Map.ofList

            w.Set(
                "loadedFavourites",
                ok r |> List.map (fun x -> x.Article.Title, x.Favourites |> List.map (fun f -> people.[f.Id.Person]) |> List.sort)
            )
        }
        |> unit

    [<StepDefinition("^I read the titles of the articles someone favourites, through Favorite\\.Id\\.Article in exists$")>]
    member _.Favourited() =
        task {
            let! r =
                repo().All(
                    plasm {
                        for a in tableOf<Article> do
                        where (exists (plasm { for f in tableOf<Favorite> do where (f.Id.Article = a.Id) }))
                        select a.Title
                    }
                )

            w.Set("favourited", ok r)
        }
        |> unit

    [<StepDefinition("^\"(.*)\" is read with the favourites of (\\w+) and (\\w+), and \"(.*)\" with none$")>]
    member _.Favourites(title: string, a: string, b: string, other: string) =
        equal
            (set [ title, [ a; b ] |> List.sort; other, [] ])
            (w.Get<(string * string list) list> "loadedFavourites" |> set)
            "each article with the names of those who favourite it"

    [<StepDefinition("^the titles are \"(.*)\"$")>]
    member _.Titles(title: string) = equal [ title ] (w.Get<string list> "favourited") "the titles"
