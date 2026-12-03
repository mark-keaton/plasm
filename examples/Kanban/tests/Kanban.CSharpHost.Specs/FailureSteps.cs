using Microsoft.FSharp.Collections;
using Microsoft.FSharp.Core;
using Plasm;
using Plasm.CSharp;
using Reqnroll;

namespace Kanban.CSharpHost.Specs;

/// Feature: Boards throws UsageException for its own mistakes and
/// UnavailableException for the database's (failures.feature): Kanban.Data's
/// Failures given each kind of failure Plasm reports.
[Binding]
public sealed class FailureSteps
{
    Exception? thrown;

    static DbError Error(string failure) => failure switch
    {
        "a query Plasm cannot translate" => DbError.NewTranslation(TranslationError.NewInvalidQuery("ordering has no meaning there")),
        "more than one row" => DbError.MoreThanOneRow,
        "the database's failure" => DbError.NewDatabase(new DbFailure(DbFailureKind.ConnectionFailure, FSharpOption<string>.None, FSharpOption<string>.None, FSharpOption<string>.None, FSharpList<string>.Empty, "connection refused", new Exception("connection refused"))),
        "a row the model cannot read" => DbError.NewMaterialization(new MaterializationError("Card", "Stage", "lost", "no such stage")),
        _ => throw new ArgumentException(failure),
    };

    static TxFailure<Unit> Failure(string failure) => failure switch
    {
        "a misused transaction" => TxFailure<Unit>.NewMisused("COMMIT inside a step"),
        "a stale copy, which it expects none of" => TxFailure<Unit>.NewConflict("Card", "a card"),
        _ => TxFailure<Unit>.NewFailed(Error(failure)),
    };

    void Catch(Action action)
    {
        try { action(); }
        catch (Exception e) { thrown = e; }
    }

    [When(@"^a read of ""(.*)"" fails with (.*)$")]
    public void ReadFails(string what, string failure) => Catch(() => Kanban.Data.Failures.read<int>(what, Error(failure)));

    [When(@"^sending cards back stops with (.*)$")]
    public void Stops(string failure) => Catch(() => Kanban.Data.Failures.stopped<Unit, int>("Sending cards back stopped", "sendAllBack", Failure(failure)));

    [Then(@"^it throws (\w+), saying ""(.*)""$")]
    public void Throws(string exception, string text)
    {
        if (thrown is null) throw new Exception("nothing was thrown");
        if (thrown.GetType().Name != exception) throw new Exception($"{thrown.GetType().Name} was thrown, not {exception}: {thrown.Message}");
        if (!thrown.Message.Contains(text)) throw new Exception($"the message is {thrown.Message}");
    }
}
