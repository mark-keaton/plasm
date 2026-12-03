/// What Boards and CardQueries throw when Plasm fails, as Plasm.CSharp's
/// Outcome does: the database's own failure, or a stored row the model cannot
/// read, is UnavailableException; a mistake in this layer's code, a query
/// Plasm cannot translate, one expected to match a row that matched several,
/// a transaction misused or stopped in a way no answer expects, is
/// UsageException (failures.feature).
[<RequireQualifiedAccess>]
module Kanban.Data.Failures

open Plasm
open Plasm.CSharp

/// A read's or a step's failure, `what` saying what was being done.
let read (what: string) (error: DbError) : 'a =
    match error with
    | DbError.Database failure -> UnavailableException($"{what}: {failure.Message}", failure.Exception) |> raise
    | DbError.Materialization _ -> UnavailableException($"{what}: {error}", null) |> raise
    | DbError.Translation _
    | DbError.MoreThanOneRow -> UsageException $"{what}: {error}" |> raise

/// A transaction that stopped with `failure`, at the step `step`, where its
/// answer expected none.
let stopped (what: string) (step: obj) (failure: TxFailure<'R>) : 'a =
    match failure with
    | TxFailure.Failed error -> read $"{what} at {step}" error
    | TxFailure.Misused message -> UsageException $"{what}: {step} was misused: {message}" |> raise
    | other -> UsageException $"{what}: {step} stopped with {other}, which no answer expects" |> raise
