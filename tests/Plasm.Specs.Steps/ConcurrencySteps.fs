namespace Plasm.Specs

open Reqnroll
open Plasm
open Plasm.TestDomain
open Plasm.TestDomain.Domain
open Plasm.TestDomain.Database

/// A record without a version field, for concurrency.feature.
module Notes =

    type NoteId = NoteId of int64

    [<Table "notes">]
    type Note =
        { Id: NoteId
          Text: string
          Author: string option }

    let model = Model.buildOrFail [] [ typeof<Note> ]

    let table =
        "drop table if exists notes;
         create table notes (id bigint generated always as identity primary key, text text not null, author text);"

open Notes

/// Feature: Changes are checked against what was read
[<Binding>]
type ConcurrencySteps(w: World) =

    let repo () = w.Get<Repo> "noteRepo"
    let read () = w.Get<Note> "note"

    let saved (r: Result<'T, TransactionError<unit>>) =
        w.Set("noteWrite", r |> Result.map ignore |> Result.mapError (fun e -> string e, (match e.Failure with TxFailure.Conflict _ -> true | _ -> false)))
        w.Set("noteConflictKey", (match r with Error e -> conflictKey e.Failure | Ok _ -> None))

    let readNote (author: string option) =
        task {
            let! inserted = repo().Transact(Tx.insert { Id = NoteId 0L; Text = "first"; Author = author }: Tx<_, unit>)
            let! stored = repo().One(plasm { for n in tableOf<Note> do where (n.Id = (ok inserted).Id) })
            w.Set("note", (ok stored).Value)
        }

    [<StepDefinition("a notes table")>]
    member _.Table() =
        task {
            do! w.Db.MakeTables(Notes.table, Notes.model)
            w.Set("noteRepo", w.Db.RepoWith(model = Notes.model))
        }
        |> unit

    [<StepDefinition("a Note read from the database")>]
    member _.ReadNote() = readNote (Some "ada") |> unit

    [<StepDefinition("a Note without an author read from the database")>]
    member _.ReadNoteWithoutAuthor() = readNote None |> unit

    [<StepDefinition("another writer changes that Note's text")>]
    member _.OtherText() = w.Db.Exec "update notes set text = 'theirs'" |> unit

    [<StepDefinition("another writer gives that Note an author")>]
    member _.OtherAuthor() = w.Db.Exec "update notes set author = 'bob'" |> unit

    [<StepDefinition("I change the text of the Note I read")>]
    member _.Change() =
        task {
            w.MarkCommands()
            let! r = repo().Transact(read () |> edit (fun n -> { n with Text = "mine" }))
            saved r
        }
        |> unit

    [<StepDefinition("I delete the Note I read")>]
    member _.Delete() =
        task {
            let! r = repo().Transact(Tx.delete (read ()): Tx<_, unit>)
            saved r
        }
        |> unit

    [<StepDefinition("I change the Note's text by its key alone")>]
    member _.ChangeByKey() =
        task {
            // A change by key alone is a bulk update: it names rows, not a record read.
            let id = (read ()).Id
            let! r = repo().Transact(Tx.execute (Bulk.update (plasm { for n in tableOf<Note> do where (n.Id = id) }, fun n -> { n with Text = "mine" })): Tx<int, unit>)

            match r with
            | Ok 1 -> w.Set("noteWrite", (Ok() : Result<unit, string * bool>))
            | other -> w.Set("noteWrite", (Error(string other, false) : Result<unit, string * bool>))
        }
        |> unit

    [<StepDefinition("the change is saved")>]
    member _.Saved() =
        match w.Get<Result<unit, string * bool>> "noteWrite" with
        | Ok() -> ()
        | Error(e, _) -> failwith $"the change failed: {e}"

    [<StepDefinition("^the (?:change|delete) fails as a conflict$")>]
    member _.Conflict() =
        match w.Get<Result<unit, string * bool>> "noteWrite" with
        | Error(_, true) -> ()
        | other -> failwithf "expected a conflict, got %A" other

    [<StepDefinition("^the (?:change|delete) fails as a conflict naming the Note's key$")>]
    member this.ConflictNaming() =
        this.Conflict()
        equal (Some(box (read ()).Id)) (w.Get<obj option> "noteConflictKey") "the key the conflict names"

    [<StepDefinition("the other writer's text is kept")>]
    member _.TheirsKept() =
        task {
            let! text = w.Db.Scalar<string>("select text from notes")
            equal "theirs" text "text"
        }
        |> unit

    [<StepDefinition("one command was sent, comparing every column with what was read")>]
    member _.OneCommand() =
        let commands = w.CommandsSinceMark
        equal 1 commands.Length "commands"
        let sql = commands.Head.Sql
        // The dialect's null-safe comparison: PostgreSQL's IS NOT DISTINCT FROM, SQLite's IS.
        let same = if w.Db.Kind = Plasm.TestDomain.Database.PostgreSQL then "IS NOT DISTINCT FROM" else "IS"
        check (sql.StartsWith "UPDATE" && sql.Contains $"\"text\" {same} " && sql.Contains $"\"author\" {same} ") sql

    [<StepDefinition("another writer changes its total without changing its version")>]
    member _.OtherTotal() =
        match w.Db.Kind with
        | Plasm.TestDomain.Database.PostgreSQL -> w.Db.Exec "update orders set total = total + 1" |> unit
        // A decimal kept as text, added by value (Plasm.Sqlite's function).
        // On the test's own connection, which has none of Plasm.Sqlite's
        // functions: any change of the total does.
        | Plasm.TestDomain.Database.SQLite -> w.Db.Exec "update orders set total = CAST(CAST(total AS REAL) + 1 AS TEXT)" |> unit

    [<StepDefinition("I change the status of the Order I read")>]
    member _.ChangeOrder() =
        task {
            let order = w.Get<Order> "order"
            let! r = w.Repo.Transact(order |> edit (fun o -> { o with Status = Published }))
            saved r
        }
        |> unit

    // Scenario: two changes that only add to a list, from the same read

    [<StepDefinition("an Order with a version, read from the database by two writers")>]
    member _.ReadByTwo() =
        task {
            let! product = Seed.product w.Db "LINE"
            let! id = Seed.order w.Db None "draft" 10m (Seed.at 1)
            let! first = w.Repo.One(plasm { for o in tableOf<Order> do where (o.Id = id) })
            let! second = w.Repo.One(plasm { for o in tableOf<Order> do where (o.Id = id) })
            let first = (ok first).Value
            equal 0 first.Lines.Length "lines read"
            w.Set("product", product)
            w.Set("firstWriter", first)
            w.Set("secondWriter", (ok second).Value)
        }
        |> unit

    [<StepDefinition("both writers add a line to the Order they read, the second after the first is saved")>]
    member _.BothAddLines() =
        task {
            let product = w.Get<ProductId> "product"

            let addLine (order: Order) =
                let line =
                    { Id = OrderLineId 0L
                      OrderId = order.Id
                      ProductId = product
                      Quantity = Quantity.unsafeOne
                      UnitPrice = 1m }

                order |> edit (fun o -> { o with Lines = o.Lines @ [ line ] })

            let! first = w.Repo.Transact(addLine (w.Get<Order> "firstWriter"): Tx<_, unit>)
            let! second = w.Repo.Transact(addLine (w.Get<Order> "secondWriter"): Tx<_, unit>)
            w.Set("firstAdd", first |> Result.map ignore)
            w.Set("secondAdd", second |> Result.map ignore)
        }
        |> unit

    [<StepDefinition("the first writer's change is saved")>]
    member _.FirstSaved() =
        match w.Get<Result<unit, TransactionError<unit>>> "firstAdd" with
        | Ok() -> ()
        | Error e -> failwith $"the first writer's change failed: {e}"

    [<StepDefinition("the second fails as a conflict naming the Order's key")>]
    member _.SecondConflict() =
        match w.Get<Result<unit, TransactionError<unit>>> "secondAdd" with
        | Error e when e.Failure.IsConflict ->
            equal (Some(box (w.Get<Order> "secondWriter").Id)) (conflictKey e.Failure) "the key the conflict names"
        | other -> failwithf "expected the second writer's change to be a conflict, got %A" other

    [<StepDefinition("the Order has exactly one new line")>]
    member _.OneNewLine() =
        task {
            let id = (w.Get<Order> "firstWriter").Id
            let! lines = w.Repo.All(plasm { for l in tableOf<OrderLine> do where (l.OrderId = id) })
            equal 1 (ok lines).Length "the Order's lines"
        }
        |> unit

    [<StepDefinition("its version advanced by one")>]
    member _.VersionAdvanced() =
        task {
            let read = w.Get<Order> "firstWriter"
            let! stored = w.Repo.One(plasm { for o in tableOf<Order> do where (o.Id = read.Id) })
            equal (read.Version + 1) (ok stored).Value.Version "the Order's version"
        }
        |> unit

