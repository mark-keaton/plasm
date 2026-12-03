/// What a C# host is given (docs/csharp.md): the cases it switches over, each
/// a record of its own, and the unions of them, each a struct of C#'s union
/// shape ([<Union>], one constructor per case, IUnion.Value), so the C#
/// compiler names a case a switch does not handle. Nothing here is null, an
/// F# option or an F# Result.
namespace Plasm.CSharp

open System
open System.Runtime.CompilerServices
open System.Text.Json
open System.Text.Json.Serialization

/// The caller's copy is older than the stored record, or the record is gone
/// since it was read: the record type, and its key's parts as text in key
/// order (one part for a typed id, a part per field for a key of several).
type Stale = { What: string; Key: string[] }

/// The rules refused: the reason's name, and why in the rules' own words.
type Refused = { Code: string; Message: string }

/// What kind of problem a field has, for C# to switch on rather than read
/// its message: the input broke a rule, its value is another record's
/// already, it names a record that does not exist, it is null where it may
/// not be, or another record still refers to it. Its JSON is the
/// member's name in camel case ("taken").
[<JsonConverter(typeof<ProblemKindJson>)>]
type ProblemKind =
    /// The input broke a rule: the domain's own check (Invalid.field), or a
    /// check the database holds.
    | Rule = 0
    /// Another record has the value already: a field marked [<Unique>], or
    /// unique within others.
    | Taken = 1
    /// The value names a record that does not exist: a typed id, a reference.
    | MissingReference = 2
    /// Null where the F# type does not let it be: the seam refuses it before
    /// F# is called (a field, an array's element), "is null"; an answer may
    /// word it as its API does.
    | Null = 3
    /// Another record's field still refers to what a delete would remove
    /// (Comment.Article): delete those first, in the same transaction.
    | Referenced = 4

/// ProblemKind's JSON, the member's name in camel case.
and ProblemKindJson() =
    inherit JsonStringEnumConverter<ProblemKind>(JsonNamingPolicy.CamelCase)

/// A field of the input that was not valid, named as C# names it (camel
/// case), why, and what kind of problem it is.
type FieldProblem =
    { Field: string
      Message: string
      Kind: ProblemKind }

/// Input that was not valid, each field with why.
type Invalid = { Problems: FieldProblem[] }

/// What is missing ("equipment"). (Declared after Stale, so that
/// `{ What = "equipment" }` is a Missing.)
type Missing = { What: string }

/// A read that can miss: the value, or what is missing.
/// The union C# switches over, one arm a case; it is not F#'s Result, and
/// nothing in it has been parsed: it is what the operation came to.
[<Struct; Union>]
type FindResult<'T when 'T: not null> =
    val private value: obj
    new(found: 'T) = { value = found :> obj }
    new(missing: Missing) = { value = missing :> obj }
    member this.Value = this.value

    interface IUnion with
        member this.Value = this.value

/// An add: the record as stored, or the input that was not valid.
/// The union C# switches over, one arm a case; it is not F#'s Result, and
/// nothing in it has been parsed: it is what the operation came to.
[<Struct; Union>]
type AddResult<'T when 'T: not null> =
    val private value: obj
    new(added: 'T) = { value = added :> obj }
    new(invalid: Invalid) = { value = invalid :> obj }
    member this.Value = this.value

    interface IUnion with
        member this.Value = this.value

/// A request about something that must be there, with input to check (a card
/// added to a board, a page of a board): the answer, Missing, or Invalid.
/// The union C# switches over, one arm a case; it is not F#'s Result, and
/// nothing in it has been parsed: it is what the operation came to.
[<Struct; Union>]
type RequestResult<'T when 'T: not null> =
    val private value: obj
    new(answer: 'T) = { value = answer :> obj }
    new(missing: Missing) = { value = missing :> obj }
    new(invalid: Invalid) = { value = invalid :> obj }
    member this.Value = this.value

    interface IUnion with
        member this.Value = this.value

/// A change: the record as stored, or why not. Every change can be Invalid,
/// since the database may refuse what it writes field by field.
/// The union C# switches over, one arm a case; it is not F#'s Result, and
/// nothing in it has been parsed: it is what the operation came to.
[<Struct; Union>]
type ChangeResult<'T when 'T: not null> =
    val private value: obj
    new(changed: 'T) = { value = changed :> obj }
    new(missing: Missing) = { value = missing :> obj }
    new(refused: Refused) = { value = refused :> obj }
    new(stale: Stale) = { value = stale :> obj }
    new(invalid: Invalid) = { value = invalid :> obj }
    member this.Value = this.value

    interface IUnion with
        member this.Value = this.value

/// A change whose rules refuse in the domain's own words, as an F# data
/// layer answers it: the record as stored, Missing, the domain's refusal
/// (`'R`, a union), Stale, or Invalid. The seam gives C# a ChangeResult of the
/// record's view, the refusal a Refused whose Code is its case's name and
/// whose Message is the refusal's own `Message`.
/// The union C# switches over, one arm a case; it is not F#'s Result, and
/// nothing in it has been parsed: it is what the operation came to.
[<Struct; Union>]
type ChangeResult<'T, 'R when 'T: not null and 'R: not null> =
    val private value: obj
    new(changed: 'T) = { value = changed :> obj }
    new(missing: Missing) = { value = missing :> obj }
    new(refused: 'R) = { value = refused :> obj }
    new(stale: Stale) = { value = stale :> obj }
    new(invalid: Invalid) = { value = invalid :> obj }
    member this.Value = this.value

    interface IUnion with
        member this.Value = this.value

/// Why a transaction stopped, in the domain's terms: what it reads is not
/// there (`Tx.orReject (Stop.Missing "job")`), or the rules refused, with the
/// domain's own reason (`Tx.ofResult Stop.Refused`). Outcome's functions read
/// it as the outcome's Missing and refusal.
[<RequireQualifiedAccess>]
type Stop<'R> =
    | Missing of what: string
    | Refused of 'R

/// The database could not be reached or failed: what was being done, and the
/// provider's exception, when there is one. ASP.NET Core answers it with a 500.
/// Outcome's functions throw it; a data layer need not make one.
type UnavailableException
    /// `message`, what was being done and why it failed ("reading notes:
    /// ..."); `inner`, the provider's exception, or null when there is none
    /// (a row the model cannot read). A mistake in the data layer's own code
    /// is UsageException instead.
    (message: string, inner: exn | null) =
    inherit Exception(message, inner)

/// The data layer used Plasm in a way Plasm refuses, a mistake in its own
/// code and not an outage: a query that cannot be translated (a bulk delete
/// over an ordered query), a query expected to match one row that matched
/// several, a transaction misused, or an outcome given a failure it has no
/// case for. ASP.NET Core answers it with a 500, as UnavailableException;
/// monitoring tells them apart. Outcome's functions throw it.
type UsageException
    /// `message`, what was being done and what Plasm refused.
    (message: string) =
    inherit Exception(message)
