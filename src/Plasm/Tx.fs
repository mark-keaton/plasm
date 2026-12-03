namespace Plasm

open System
open System.Collections.Generic
open System.Data
open System.Data.Common
open System.Threading
open System.Threading.Tasks

/// Where a transaction step is written, and what it does: Plasm finds a step
/// by its file and line, so a step needs no name (typed-transactions.feature).
type TxStep =
    { File: string
      Line: int
      /// "insert Customer", "all Order", "count Customer", "run", "commit", ...
      Action: string }

    override s.ToString() =
        if s.Line = 0 then s.Action else $"{IO.Path.GetFileName s.File}:{s.Line} ({s.Action})"

/// Why a transaction failed. `Rejected` carries the transaction's own reason,
/// of its error type 'E; the other cases are Plasm's. Cases are qualified
/// (`TxFailure.Rejected`) so they never collide with domain unions.
[<RequireQualifiedAccess>]
type TxFailure<'E> =
    /// `Tx.fail`, `Tx.orReject`, `Tx.ofResult`, or a `Tx.run` step returning Error.
    | Rejected of 'E
    /// Declared-constraint errors of the step's record, by field.
    | InvalidChanges of entity: string * errors: FieldError list
    /// Optimistic concurrency conflict (or the row no longer exists): the
    /// record's type, and the key of the record that was stale, the value of
    /// its key field (its id, or the key record of a composite key), boxed.
    | Conflict of entity: string * key: obj
    /// The step could not be translated, the provider could not perform it,
    /// the database failed, or a row could not be read back.
    | Failed of DbError
    /// A `Tx.run` step's command tried to control the transaction.
    | Misused of message: string

/// A failed transaction. Every write in it was rolled back.
[<StructuredFormatDisplay("{Display}")>]
type TransactionError<'E> =
    { /// The step that failed (its Action is "commit" if the commit itself failed).
      Step: TxStep
      Failure: TxFailure<'E>
      /// Steps that had completed before the failure; their effects were rolled back.
      RolledBack: TxStep list
      /// Attempts made (more than one only with a retry policy).
      Attempts: int
      /// Time waited between attempts, as the retry policy said.
      Waited: TimeSpan }

    /// What failed, in words, then where (F# Interactive shows this):
    /// `Customer: Email has already been taken (customers_email_key), at Shop.fs:12 (insert Customer)`.
    member e.Display =
        let reason =
            match e.Failure with
            // Written by Reflection.Shown, as every value in a message is.
            | TxFailure.Rejected r -> $"rejected: {Reflection.Shown.typed typeof<'E> (box r)}"
            | TxFailure.InvalidChanges(entity, errors) ->
                let named (f: FieldError) =
                    match f.Kind with
                    | FieldErrorKind.UniqueConstraint n
                    | FieldErrorKind.ForeignKeyConstraint n
                    | FieldErrorKind.CheckConstraint n -> $"{f.Field} {f.Message} ({n})"
                    | FieldErrorKind.Referenced n -> $"{f.Message} ({n})"
                    | _ -> $"{f.Field} {f.Message}"

                let all = errors |> List.map named |> String.concat "; "
                $"{entity}: {all}"
            | TxFailure.Conflict(entity, key) -> $"{entity} {Reflection.Shown.value key}: changed or deleted by another writer since it was read"
            | TxFailure.Failed d -> $"failed: {d}"
            | TxFailure.Misused m -> $"misused: {m}"

        let rolledBack = if e.RolledBack.IsEmpty then "" else $"; rolled back {e.RolledBack.Length} earlier step(s)"
        $"{reason}, at {e.Step}{rolledBack}"

    override e.ToString() = e.Display

/// Raised when a `Tx.run` step's command would end or nest the transaction.
exception internal TransactionControlException of string with
    override e.Message = e.Data0

/// A command that refuses transaction-control statements (COMMIT, ROLLBACK,
/// END, BEGIN, START, ABORT, SAVEPOINT, RELEASE) before they reach the server.
[<Sealed; AllowNullLiteral>]
type internal GuardedCommand(inner: DbCommand) =
    inherit DbCommand()

    static let comments = Text.RegularExpressions.Regex(@"/\*.*?\*/|--[^\n]*", Text.RegularExpressions.RegexOptions.Singleline)

    static let control =
        set [ "COMMIT"; "ROLLBACK"; "END"; "BEGIN"; "START"; "ABORT"; "SAVEPOINT"; "RELEASE" ]

    let check () =
        let text = comments.Replace(inner.CommandText, " ")

        for statement in text.Split(';') do
            let first =
                statement.Trim().Split([| ' '; '\t'; '\r'; '\n'; '(' |], StringSplitOptions.RemoveEmptyEntries)
                |> Array.tryHead
                |> Option.map (fun w -> w.ToUpperInvariant())

            match first with
            | Some w when control.Contains w ->
                raise (
                    TransactionControlException
                        $"a Tx.run step cannot control the transaction ({w}); the transaction is committed or rolled back by Repo.Transact"
                )
            | _ -> ()

    override _.CommandText
        with get () = inner.CommandText
        and set v = inner.CommandText <- v

    override _.CommandTimeout
        with get () = inner.CommandTimeout
        and set v = inner.CommandTimeout <- v

    override _.CommandType
        with get () = inner.CommandType
        and set v = inner.CommandType <- v

    override _.DesignTimeVisible
        with get () = inner.DesignTimeVisible
        and set v = inner.DesignTimeVisible <- v

    override _.UpdatedRowSource
        with get () = inner.UpdatedRowSource
        and set v = inner.UpdatedRowSource <- v

    override _.DbConnection
        with get () = inner.Connection
        and set _ = invalidOp "a Tx.run step's command stays on the transaction's connection"

    override _.DbTransaction
        with get () = inner.Transaction
        and set _ = invalidOp "a Tx.run step's command stays in the transaction"

    override _.DbParameterCollection = inner.Parameters
    override _.Cancel() = inner.Cancel()
    override _.CreateDbParameter() = inner.CreateParameter()
    override _.Prepare() = inner.Prepare()

    override _.ExecuteNonQuery() =
        check ()
        Driver.callSync (fun () -> inner.ExecuteNonQuery())

    override _.ExecuteScalar() =
        check ()
        Driver.callSync (fun () -> inner.ExecuteScalar())

    override _.ExecuteDbDataReader(behavior) =
        check ()
        Driver.callSync (fun () -> inner.ExecuteReader(behavior))

    override _.ExecuteNonQueryAsync(ct) =
        check ()
        Driver.call (fun () -> inner.ExecuteNonQueryAsync(ct))

    override _.ExecuteScalarAsync(ct) =
        check ()
        Driver.call (fun () -> inner.ExecuteScalarAsync(ct))

    override _.ExecuteDbDataReaderAsync(behavior, ct) =
        check ()
        Driver.call (fun () -> inner.ExecuteReaderAsync(behavior, ct))

    override _.Dispose(disposing) =
        if disposing then inner.Dispose()
        base.Dispose disposing

/// What a `Tx.run` step may use: commands that run inside the transaction.
/// Only database work belongs here: anything else cannot be rolled back. The
/// transaction itself is not exposed, and a command that would end or nest it
/// (COMMIT, ROLLBACK, BEGIN, ...) is refused before it is sent.
[<Sealed>]
type TxContext internal (connection: DbConnection, transaction: DbTransaction, ct: CancellationToken) =
    /// A new command on the transaction's connection, enlisted in the transaction.
    member _.CreateCommand() : DbCommand =
        let cmd = connection.CreateCommand()
        cmd.Transaction <- transaction
        new GuardedCommand(cmd) :> DbCommand

    member _.CancellationToken = ct

type internal TxRuntime =
    { Session: Execution.Session
      Model: Model
      Completed: ResizeArray<TxStep> }

/// A description of database work to run atomically, giving a 'T or failing
/// with a rejection of type 'E (see TxFailure). Building one performs no
/// database access; run it with `Repo.Transact`.
type Tx<'T, 'E> =
    internal
    | Pure of 'T
    | Effect of (TxRuntime -> Task<Result<'T, TxStep * TxFailure<'E>>>)
    /// One write, as round trips that can travel with other writes'
    /// (Tx.traverse): refused before anything is sent when its checks fail,
    /// and None when its statements were not sent because another's failed.
    | Write of TxStep * (TxRuntime -> Result<Execution.Round<Result<'T, TxFailure<'E>> option>, TxFailure<'E>>)

/// Retry behaviour for transactions. The default is no retries: application
/// steps are never re-run silently.
type RetryPolicy =
    { MaxAttempts: int
      ShouldRetry: DbFailure -> bool
      /// How long to wait after attempt n (from 1) fails, before the next.
      Wait: int -> TimeSpan }

    static member None =
        { MaxAttempts = 1
          ShouldRetry = fun _ -> false
          Wait = fun _ -> TimeSpan.Zero }

    /// Retries serialization failures and deadlocks, re-running the whole
    /// description (including its reads) in a fresh transaction, after a wait:
    /// 10 ms after the first attempt, doubling after each, each drawn between
    /// half and the whole so that two transactions that failed together do not
    /// try again together. A serialization failure means another transaction
    /// is committing what this one depends on; tried again at once, this one
    /// can spend every attempt while that commit is being written (a commit
    /// takes a few milliseconds on an idle local server, tens on a loaded or
    /// distant one). Five attempts wait at most 150 ms in all.
    static member OnSerializationFailure(maxAttempts: int) =
        { MaxAttempts = maxAttempts
          ShouldRetry =
            fun f ->
                match f.Kind with
                | DbFailureKind.SerializationFailure
                | DbFailureKind.Deadlock -> true
                | _ -> false
          Wait =
            fun attempt ->
                let whole = 10.0 * Math.Pow(2.0, float (attempt - 1))
                TimeSpan.FromMilliseconds(whole * (0.5 + 0.5 * Random.Shared.NextDouble())) }

/// The internals shared by the steps.
module internal TxCore =

    /// `body`, with what it throws that is a failure as that failure.
    let guarded (rt: TxRuntime) (body: unit -> Task<Result<'T, TxFailure<'E>>>) : Task<Result<'T, TxFailure<'E>>> =
        task {
            try
                return! body ()
            with
            | :? OperationCanceledException as ex -> return Err.rethrow ex
            | Execution.MaterializationFailure m -> return Error(TxFailure.Failed(DbError.Materialization m))
            | Translate.TranslationFailure t -> return Error(TxFailure.Failed(DbError.Translation t))
            | ex ->
                match Driver.classify rt.Session.Provider ex with
                | Some f -> return Error(TxFailure.Failed(DbError.Database f))
                | None -> return Err.rethrow ex
        }

    let step (at: TxStep) (body: TxRuntime -> Task<Result<'T, TxFailure<'E>>>) : Tx<'T, 'E> =
        Effect(fun rt ->
            task {
                let! outcome = guarded rt (fun () -> body rt)

                match outcome with
                | Ok v ->
                    rt.Completed.Add at
                    return Ok v
                | Error f -> return Error(at, f)
            })

    /// A write on its own: its round trips, then its outcome.
    let private alone (at: TxStep) (plan: TxRuntime -> Result<Execution.Round<Result<'T, TxFailure<'E>> option>, TxFailure<'E>>) =
        step at (fun rt ->
            task {
                match plan rt with
                | Error f -> return Error f
                | Ok round ->
                    match! Execution.Round.run rt.Session round with
                    | Some outcome -> return outcome
                    | None -> return invalidOp "a write's statements were not sent, and none failed"
            })

    let run' (rt: TxRuntime) (tx: Tx<'T, 'E>) =
        match tx with
        | Pure v -> Task.FromResult(Ok v)
        | Effect f -> f rt
        | Write(at, plan) ->
            match alone at plan with
            | Effect f -> f rt
            | _ -> invalidOp "a step is an effect"

    let bind (f: 'T -> Tx<'U, 'E>) (tx: Tx<'T, 'E>) : Tx<'U, 'E> =
        match tx with
        | Pure v -> f v
        | _ ->
            Effect(fun rt ->
                task {
                    match! run' rt tx with
                    | Ok v -> return! run' rt (f v)
                    | Error e -> return Error e
                })

    let at (file: string) (line: int) (action: string) = { File = file; Line = line; Action = action }

    let write (at: TxStep) (cs: Changeset<'T>) : Tx<'T, 'E> =
        let failure (rt: TxRuntime) (f: Writes.Failure) : TxFailure<'E> =
            match f with
            | Writes.Invalid s -> TxFailure.InvalidChanges(typeof<'T>.Name, (Changeset<'T>(s)).Errors)
            | Writes.Stale s -> TxFailure.Conflict(typeof<'T>.Name, Writes.keyOf rt.Model s)
            | Writes.Failed f -> TxFailure.Failed(DbError.Database f)
            | Writes.Unsupported op -> TxFailure.Failed(DbError.Translation(TranslationError.UnsupportedByProvider(op, rt.Session.Provider.Dialect.Name)))

        Write(
            at,
            fun rt ->
                match Writes.plan rt.Model rt.Session cs.State with
                | Error f -> Error(failure rt f)
                | Ok round ->
                    Ok(
                        round
                        |> Execution.Round.map (function
                            | Ok v -> Some(Ok(unbox<'T> v))
                            | Error(Some f) -> Some(Error(failure rt f))
                            | Error None -> None)
                    )
        )

    let mutable private savepoints = 0L

    /// A savepoint's name, never one in use (tx-attempt.feature).
    let savepoint () = $"plasm_attempt_{System.Threading.Interlocked.Increment(&savepoints)}"

    /// Why this provider cannot take a row lock, if it cannot (row-locks.feature).
    let lockable (rt: TxRuntime) : TxFailure<'E> option =
        let dialect = rt.Session.Provider.Dialect

        if dialect.Capabilities.RowLocking then
            None
        else
            Some(TxFailure.Failed(DbError.Translation(TranslationError.UnsupportedByProvider("row locks", dialect.Name))))

    /// The rows of a query, inside the transaction.
    let rows (rt: TxRuntime) (query: Query<'T>) : Task<Result<'T list, TxFailure<'E>>> =
        let rt = { rt with Session = { rt.Session with Args = query.Def.Args } }

        task {
          if not query.Def.Joins.IsEmpty then
            match Translate.projection rt.Model (ref false) query.Def None with
            | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
            | Ok(select, shape) ->
                let! rows = Execution.readProjection rt.Session rt.Model select shape query.Def.Root.Name
                return Ok(rows |> List.map unbox<'T>)
          else
            match Planner.plan rt.Session.Provider.Dialect rt.Model query.Def with
            | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
            | Ok plan ->
                let! rows = Execution.readRoot rt.Session plan
                return Ok(rows |> List.map unbox<'T>)
        }

    /// The rows of a projection, inside the transaction.
    let projected (rt: TxRuntime) (projection: Projection<'R>) : Task<Result<'R list, TxFailure<'E>>> =
        let rt = { rt with Session = { rt.Session with Args = projection.Def.Args } }

        task {
          if not projection.Def.Includings.IsEmpty then
            match Planner.including rt.Session.Provider.Dialect rt.Model projection.Def with
            | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
            | Ok plan ->
                let! rows = Execution.readIncluding rt.Session rt.Model plan
                return Ok(rows |> List.map unbox<'R>)
          else
            match Translate.projection rt.Model (ref false) projection.Def (Some projection.Select) with
            | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
            | Ok(select, shape) ->
                let! rows = Execution.readProjection rt.Session rt.Model select shape projection.Def.Root.Name
                return Ok(rows |> List.map unbox<'R>)
        }

open System.Runtime.CompilerServices
open System.Runtime.InteropServices

/// The steps of a transaction. Each is located by where it is written (its
/// caller's file and line), so none needs a name:
/// `transaction { let! o = Tx.insert order ... }`.
[<AbstractClass; Sealed>]
type Tx =

    /// A transaction that gives `v` without database work.
    static member ret(v: 'T) : Tx<'T, 'E> = Pure v

    static member bind (f: 'T -> Tx<'U, 'E>) : Tx<'T, 'E> -> Tx<'U, 'E> = TxCore.bind f

    static member map (f: 'T -> 'U) : Tx<'T, 'E> -> Tx<'U, 'E> = TxCore.bind (f >> Pure)

    /// Inserts a record; gives it back as stored (with its generated key),
    /// with what it owns.
    static member insert
        (
            value: 'T,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T, 'E> =
        let at = TxCore.at file line $"insert {typeof<'T>.Name}"
        TxCore.write at (Changeset.insert value)

    /// Updates `original`, the record a change was made from, to `changed`:
    /// only the columns that differ are written, and what it owns is written by
    /// difference. The version (or, for a record without one, every column)
    /// `original` was read at is checked; a change made from a copy a caller saw
    /// earlier reads `original` with Tx.oneAsSeen.
    static member update
        (
            original: 'T,
            changed: 'T,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T, 'E> =
        let at = TxCore.at file line $"update {typeof<'T>.Name}"
        TxCore.write at (original |> Changeset.edit (fun _ -> changed))

    /// Deletes a record read (and what it owns).
    static member delete
        (
            value: 'T,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T, 'E> =
        let at = TxCore.at file line $"delete {typeof<'T>.Name}"
        TxCore.write at (Changeset.delete value)

    /// Every row a query matches, inside the transaction.
    static member all
        (
            query: Query<'T>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T list, 'E> =
        TxCore.step (TxCore.at file line $"all {typeof<'T>.Name}") (fun rt -> TxCore.rows rt query)

    /// Every row a locked query matches, each held until the transaction ends
    /// (row-locks.feature).
    static member all
        (
            locked: Locked<'T>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T list, 'E> =
        TxCore.step (TxCore.at file line $"all {typeof<'T>.Name}") (fun rt ->
            match TxCore.lockable rt with
            | Some refused -> Task.FromResult(Error refused)
            | None -> TxCore.rows rt (Query<'T>(locked.Def)))

    /// The one row a locked query matches, or None, held until the transaction
    /// ends; more than one is a failure (DbError.MoreThanOneRow).
    static member one
        (
            locked: Locked<'T>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T option, 'E> =
        TxCore.step (TxCore.at file line $"one {typeof<'T>.Name}") (fun rt ->
            task {
                let limited = Query<'T>(OneRow.limit rt.Model locked.Def)

                match TxCore.lockable rt with
                | Some refused -> return Error refused
                | None ->

                match! TxCore.rows rt limited with
                | Ok [] -> return Ok None
                | Ok [ row ] -> return Ok(Some row)
                | Ok _ -> return Error(TxFailure.Failed DbError.MoreThanOneRow)
                | Error e -> return Error e
            })

    /// Every row a projection (a query ending in `select`, or binding loads)
    /// returns, inside the transaction.
    static member all
        (
            projection: Projection<'R>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'R list, 'E> =
        TxCore.step (TxCore.at file line $"all {projection.Def.Root.Name}") (fun rt -> TxCore.projected rt projection)

    /// The one row a query matches, or None; more than one is a failure
    /// (DbError.MoreThanOneRow). Turn None into a rejection with Tx.orReject.
    static member one
        (
            query: Query<'T>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T option, 'E> =
        TxCore.step (TxCore.at file line $"one {typeof<'T>.Name}") (fun rt ->
            task {
                let limited = Query<'T>(OneRow.limit rt.Model query.Def)

                match! TxCore.rows rt limited with
                | Ok [] -> return Ok None
                | Ok [ row ] -> return Ok(Some row)
                | Ok _ -> return Error(TxFailure.Failed DbError.MoreThanOneRow)
                | Error e -> return Error e
            })

    /// The one row a query matches as a caller saw it: None if there is none,
    /// a Conflict if its version is no longer `seen`, the version the caller's
    /// copy was read at (one that came back from a client). Checked where it is
    /// read, so nothing is decided on a record the caller has not seen; the
    /// update made from it checks the version again. A record without a
    /// [<Version>] field cannot be read so (TxFailure.Misused).
    static member oneAsSeen
        (
            query: Query<'T>,
            seen: int,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T option, 'E> =
        TxCore.step (TxCore.at file line $"oneAsSeen {typeof<'T>.Name}") (fun rt ->
            task {
                match rt.Model.Schema typeof<'T> with
                | Ok schema when schema.Version.IsNone ->
                    return
                        Error(
                            TxFailure.Misused
                                $"{typeof<'T>.Name} has no version field, so there is no version a caller saw to check; read it with Tx.one, and the update made from it checks every column it was read with"
                        )
                | Ok schema when query.Def.Joins.IsEmpty ->
                    // The version is checked on the row as read, before what the
                    // record owns is loaded: a stale copy costs one SELECT.
                    let v = schema.Version.Value
                    let mutable staleKey: obj = null
                    let limited = Query<'T>(OneRow.limit rt.Model query.Def)
                    let session = { rt.Session with Args = limited.Def.Args }

                    match Planner.plan session.Provider.Dialect rt.Model limited.Def with
                    | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
                    | Ok plan ->
                        let current (rows: Collections.Generic.IReadOnlyList<obj[]>) =
                            if rows.Count = 1 && unbox<int> rows.[0].[v.Index] <> seen then
                                staleKey <- rows.[0].[schema.Key.Index]
                                false
                            else
                                true

                        match! Execution.readRootIf session plan current with
                        | None -> return Error(TxFailure.Conflict(typeof<'T>.Name, staleKey))
                        | Some [] -> return Ok None
                        | Some [ row ] -> return Ok(Some(unbox<'T> row))
                        | Some _ -> return Error(TxFailure.Failed DbError.MoreThanOneRow)
                | found ->
                    let limited = Query<'T>(OneRow.limit rt.Model query.Def)

                    match! TxCore.rows rt limited with
                    | Ok [] -> return Ok None
                    | Ok [ row ] ->
                        let stale =
                            match found with
                            | Ok schema ->
                                let values = schema.Shape.Deconstruct(box row)

                                schema.Version
                                |> Option.filter (fun v -> unbox<int> values.[v.Index] <> seen)
                                |> Option.map (fun _ -> values.[schema.Key.Index])
                            | Error _ -> None

                        match stale with
                        | Some key -> return Error(TxFailure.Conflict(typeof<'T>.Name, key))
                        | None -> return Ok(Some row)
                    | Ok _ -> return Error(TxFailure.Failed DbError.MoreThanOneRow)
                    | Error e -> return Error e
            })

    /// How many rows a query matches, counted by the database.
    static member count
        (
            query: Query<'T>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<int64, 'E> =
        TxCore.step (TxCore.at file line $"count {typeof<'T>.Name}") (fun rt ->
            task {
                let session = { rt.Session with Args = query.Def.Args }

                match Translate.countSelect rt.Model (ref false) query.Def with
                | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
                | Ok select ->
                    let! rows = Execution.query session (Sql.renderSelect session.Provider.Dialect select) (fun r -> Convert.ToInt64(r.GetValue 0))
                    return Ok rows.[0]
            })

    /// Runs a bulk write (Bulk.update / delete / insert / upsert) as a step.
    static member execute
        (
            write: BulkWrite<'R>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'R, 'E> =
        TxCore.step (TxCore.at file line "execute") (fun rt ->
            task {
                match BulkExec.commands rt.Model rt.Session.Provider.Dialect write.Def with
                | Error e -> return Error(TxFailure.Failed(DbError.Translation e))
                | Ok cmds ->
                    let args =
                        match write.Def with
                        | UpdateAll(q, _, _)
                        | DeleteAll(q, _) -> q.Args
                        | InsertAll _ -> [||]

                    match write.Def with
                    | DeleteAll(q, _) ->
                        // A row another record's field still refers to is that
                        // field's error, as for Tx.delete (delete-referenced.feature).
                        let! ran =
                            task {
                                try
                                    let! v = BulkExec.run { rt.Session with Args = args } rt.Model write.Def cmds
                                    return Choice1Of2 v
                                with ex ->
                                    return Choice2Of2 ex
                            }

                        match ran with
                        | Choice1Of2 v -> return Ok(write.Finish v)
                        | Choice2Of2(:? OperationCanceledException as ex) -> return Err.rethrow ex
                        | Choice2Of2 ex ->
                            match rt.Model.Schema q.Root, Driver.classify rt.Session.Provider ex with
                            | Ok schema, Some failure ->
                                match Writes.referencedBy rt.Model schema failure with
                                | Some errors -> return Error(TxFailure.InvalidChanges(schema.Name, errors))
                                | None -> return Err.rethrow ex
                            | _ -> return Err.rethrow ex
                    | _ ->
                        let! v = BulkExec.run { rt.Session with Args = args } rt.Model write.Def cmds
                        return Ok(write.Finish v)
            })

    /// Runs hand-written SQL as a step, reading rows as `'R` (see `Repo.Sql`).
    static member sql<'R, 'E>
        (
            sql: FormattableString,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'R list, 'E> =
        TxCore.step (TxCore.at file line "sql") (fun rt ->
            task {
                let cmd = Execution.rawCommand rt.Model rt.Session.Provider.Dialect sql
                let! rows = Execution.rawRecords rt.Session rt.Model typeof<'R> cmd
                return Ok(rows |> Seq.map unbox<'R> |> List.ofSeq)
            })

    /// Runs a hand-written command as a step, returning the affected row count.
    static member executeSql
        (
            sql: FormattableString,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<int, 'E> =
        TxCore.step (TxCore.at file line "executeSql") (fun rt ->
            task {
                let cmd = Execution.rawCommand rt.Model rt.Session.Provider.Dialect sql
                let! n = Execution.execute rt.Session cmd
                return Ok n
            })

    /// Tries `step` under a savepoint (tx-attempt.feature): Ok with what it
    /// gave, its writes kept, or Error with its failure, everything it wrote
    /// undone and the transaction able to go on. A failure that ends the
    /// transaction itself (a serialization failure, a deadlock, a lost
    /// connection, a misused step) is the transaction's, not the attempt's.
    /// Attempts nest, each its own savepoint.
    static member attempt
        (
            step: Tx<'T, 'E>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<Result<'T, TxFailure<'E>>, 'E> =
        let at = TxCore.at file line "attempt"

        let caught (f: TxFailure<'E>) =
            match f with
            | TxFailure.Misused _ -> false
            | TxFailure.Failed(DbError.Database d) ->
                match d.Kind with
                | DbFailureKind.SerializationFailure
                | DbFailureKind.Deadlock
                | DbFailureKind.ConnectionFailure
                | DbFailureKind.RepositoryClosed -> false
                | _ -> true
            | _ -> true

        Effect(fun rt ->
            task {
                let transaction = rt.Session.Transaction.Value
                let name = TxCore.savepoint ()
                let before = rt.Completed.Count

                let around (send: unit -> unit) =
                    TxCore.guarded rt (fun () ->
                        task {
                            send ()
                            return Ok()
                        })

                match! around (fun () -> transaction.Save name) with
                | Error f -> return Error(at, f)
                | Ok() ->
                    match! TxCore.run' rt step with
                    | Ok v ->
                        match! around (fun () -> transaction.Release name) with
                        | Error f -> return Error(at, f)
                        | Ok() ->
                            rt.Completed.Add at
                            return Ok(Ok v)
                    | Error(_, f) when caught f ->
                        match! around (fun () -> transaction.Rollback name) with
                        | Error f -> return Error(at, f)
                        | Ok() ->
                            // What the attempt did is undone: no later failure reports it.
                            rt.Completed.RemoveRange(before, rt.Completed.Count - before)
                            rt.Completed.Add at
                            return Ok(Error f)
                    | Error e -> return Error e
            })

    /// Fails the transaction here with `reason`, its own error type.
    static member fail
        (
            reason: 'E,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T, 'E> =
        TxCore.step (TxCore.at file line "fail") (fun _ -> Task.FromResult(Error(TxFailure.Rejected reason)))

    /// The value, or this rejection when there is none:
    /// `Tx.one query |> Tx.orReject (Missing "board")`.
    static member orReject
        (
            reason: 'E,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T option, 'E> -> Tx<'T, 'E> =
        TxCore.bind (function
            | Some v -> Pure v
            | None -> Tx.fail (reason, file, line))

    /// A decision's value, or its Error as a rejection:
    /// `Card.start ... |> Tx.ofResult Refused`.
    static member ofResult
        (
            reject: 'D -> 'E,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Result<'T, 'D> -> Tx<'T, 'E> =
        function
        | Ok v -> Pure v
        | Error d -> Tx.fail (reject d, file, line)

    /// A custom database step. It must only perform database work through the
    /// given context; external effects cannot be rolled back. Its Error is a
    /// rejection.
    static member run
        (
            f: TxContext -> Task<Result<'T, 'E>>,
            [<CallerFilePath; Optional; DefaultParameterValue("")>] file: string,
            [<CallerLineNumber; Optional; DefaultParameterValue(0)>] line: int
        ) : Tx<'T, 'E> =
        TxCore.step (TxCore.at file line "run") (fun rt ->
            task {
                let ctx =
                    TxContext(rt.Session.Connection, Sandboxes.unwrap rt.Session.Transaction.Value, rt.Session.Ct)

                try
                    match! f ctx with
                    | Ok v -> return Ok v
                    | Error r -> return Error(TxFailure.Rejected r)
                with TransactionControlException m ->
                    return Error(TxFailure.Misused m)
            })

    /// Runs `f` for each item, in order. The items are independent, so when
    /// each is one write their statements travel together, a round trip for
    /// each level a write needs (round-trips.feature): every item is checked
    /// first, and a failure is the first failed item's, the items before it
    /// rolled back as if they had run one after another. An item of more than
    /// one step runs after the one before it.
    static member traverse (f: 'a -> Tx<'b, 'E>) : 'a list -> Tx<'b list, 'E> =
        fun items ->
            let txs = items |> List.map f
            let writes = txs |> List.filter (function Write _ -> true | _ -> false)
            let together = txs |> List.forall (function Pure _ | Write _ -> true | Effect _ -> false)

            if not together || writes.Length < 2 then
                // One at a time, each item after the one before.
                let rec chain acc (rest: Tx<'b, 'E> list) =
                    match rest with
                    | [] -> Pure(List.rev acc)
                    | tx :: more -> tx |> TxCore.bind (fun v -> chain (v :: acc) more)

                chain [] txs
            else
                Effect(fun rt ->
                    task {
                        // Every item is checked before anything is sent.
                        let planned =
                            txs
                            |> List.map (function
                                | Pure v -> Ok(None, Execution.Round.Done(Some(Ok v)))
                                | Write(at, plan) -> plan rt |> Result.map (fun round -> Some at, round) |> Result.mapError (fun f -> at, f)
                                | Effect _ -> invalidOp "only writes travel together")

                        match planned |> List.tryPick (function Error e -> Some e | Ok _ -> None) with
                        | Some(at, f) -> return Error(at, f)
                        | None ->
                            let steps = planned |> List.map (function Ok(at, _) -> at | Error _ -> None)
                            let rounds = planned |> List.map (function Ok(_, round) -> round | Error _ -> Execution.Round.Done None)
                            let first = steps |> List.pick id

                            match! TxCore.guarded rt (fun () -> task { let! all = Execution.Round.run rt.Session (Execution.Round.all rounds) in return Ok all }) with
                            | Error f -> return Error(first, f)
                            | Ok outcomes ->
                                let items = List.zip steps outcomes
                                let failedAt = items |> List.tryFindIndex (fun (_, o) -> match o with Some(Error _) -> true | _ -> false)

                                match failedAt with
                                | Some i ->
                                    // The items before it count as run, as one after another.
                                    for at, _ in List.take i items do
                                        at |> Option.iter rt.Completed.Add

                                    match items.[i] with
                                    | Some at, Some(Error f) -> return Error(at, f)
                                    | _ -> return invalidOp "a failed item is a write"
                                | None ->
                                    let values =
                                        [ for at, o in items ->
                                              match o with
                                              | Some(Ok v) ->
                                                  at |> Option.iter rt.Completed.Add
                                                  v
                                              | _ -> invalidOp "a write's statements were not sent, and none failed" ]

                                    return Ok values
                    })

type TxBuilder() =
    member _.Return(v: 'T) : Tx<'T, 'E> = Pure v
    member _.ReturnFrom(tx: Tx<'T, 'E>) = tx
    member _.Bind(tx: Tx<'T, 'E>, f: 'T -> Tx<'U, 'E>) = TxCore.bind f tx
    member _.Zero() : Tx<unit, 'E> = Pure()
    member _.Delay(f: unit -> Tx<'T, 'E>) = f ()
    member _.Combine(a: Tx<unit, 'E>, b: Tx<'T, 'E>) = TxCore.bind (fun () -> b) a

[<AutoOpen>]
module TxBuilderInstance =
    /// Describes a transaction: `transaction { let! o = Tx.insert order ... }`.
    let transaction = TxBuilder()
