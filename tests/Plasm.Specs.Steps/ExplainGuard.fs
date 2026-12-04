namespace Plasm.Specs

open System
open Reqnroll
open Plasm

/// Every read any scenario makes, its commands checked against its Explain
/// (explain-commands.feature): Explain lists every command a read sends. A
/// read that sends a command Explain does not list, or sends its own SELECT
/// other than once, fails with both lists. A load runs once per batch of
/// keys, or not at all when nothing was found to load for, so the commands
/// are compared as distinct SQL.
[<Binding>]
type ExplainGuard() =
    /// Whether a statement controls the transaction rather than reads.
    static let control (sql: string) =
        let t = sql.TrimStart().ToUpperInvariant()
        [ "BEGIN"; "COMMIT"; "ROLLBACK"; "SET "; "SAVEPOINT"; "RELEASE"; "START TRANSACTION" ] |> List.exists t.StartsWith

    /// A command as one batch's SQL, whatever its batch: SQLite sends a load's
    /// keys as a parameter each, `IN (@p0, @p1)`, and Explain shows a batch of
    /// one, `IN (@p0)`; a list of parameters, of rows of them for a key of
    /// several parts, is one batch's keys, and the parameters after it are
    /// numbered after them.
    static let batch (sql: string) =
        let keys = Text.RegularExpressions.Regex.Replace(sql, @"\((?:\s*\(?\s*@p\d+(?:\s*,\s*@p\d+)*\s*\)?\s*,?)+\s*\)", "(@keys)")
        // The parameters after a batch's keys are numbered after them.
        Text.RegularExpressions.Regex.Replace(keys, @"@p\d+", "@p")

    static member Check (plan: Result<QueryPlan, TranslationError>) (sent: string list) =
        match plan with
        | Error _ -> ()
        | Ok p ->
            let rec loads (steps: LoadStep list) = steps |> List.collect (fun l -> batch l.Sql :: loads l.Children)
            let explained = batch p.Sql :: loads p.Loads
            let reads = sent |> List.filter (control >> not) |> List.map batch
            let hidden = reads |> List.filter (fun q -> not (List.contains q explained)) |> List.distinct
            let mains = reads |> List.filter ((=) (batch p.Sql)) |> List.length

            if not hidden.IsEmpty || (not reads.IsEmpty && mains <> 1) then
                let show (xs: string list) = xs |> List.map (fun x -> "  " + x.ReplaceLineEndings " ") |> String.concat "\n"

                raise (
                    InvalidOperationException(
                        $"Explain does not list every command the read sent ({mains} of its own SELECT).\nExplain:\n{show explained}\nSent:\n{show reads}"
                    )
                )

    [<BeforeTestRun>]
    static member On() = Repo.ExplainGuard <- Some ExplainGuard.Check
