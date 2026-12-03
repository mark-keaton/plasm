/// A field of a request that a change may leave out (docs/csharp.md): Keep
/// when C# leaves it out, Set when C# gives it, null included where the type
/// lets it be null. An update's request says which of its fields it changes
/// with it, and its JSON tells a field left out from one sent as null.
namespace Plasm.CSharp

open System
open System.Collections.Generic
open System.Text.Json
open System.Text.Json.Serialization
open System.Text.Json.Serialization.Metadata

/// Keep (left out), or Set of a value. Its default is Keep, so a field C#
/// leaves out, or JSON does not name, is kept; a value of 'T converts to Set.
[<Struct; CustomEquality; NoComparison>]
type Edit<'T> =
    val private given: bool
    val private value: 'T

    private new(value: 'T) = { given = true; value = value }

    /// Whether the field was given: Set.
    member this.IsGiven = this.given

    /// What was given. A Keep has none: InvalidOperationException.
    member this.Value: 'T =
        if this.given then
            this.value
        else
            raise (InvalidOperationException($"Edit<{typeof<'T>.Name}> is Keep, the field left out, and has no Value: ask IsGiven first"))

    /// The field left out.
    static member Keep: Edit<'T> = Unchecked.defaultof<Edit<'T>>

    /// The field given, as `value`.
    static member Set(value: 'T) : Edit<'T> = Edit<'T>(value)

    static member op_Implicit(value: 'T) : Edit<'T> = Edit<'T>(value)

    override this.Equals(other: obj) =
        match other with
        | :? Edit<'T> as o -> o.given = this.given && (not this.given || EqualityComparer<'T>.Default.Equals(o.value, this.value))
        | _ -> false

    override this.GetHashCode() =
        if this.given then EqualityComparer<'T>.Default.GetHashCode this.value else 0

    override this.ToString() =
        if this.given then $"Set {this.value}" else "Keep"

    interface IEquatable<Edit<'T>> with
        member this.Equals(o: Edit<'T>) =
            o.given = this.given && (not this.given || EqualityComparer<'T>.Default.Equals(o.value, this.value))

/// Reading an Edit in F#: `match changes.Bio with Edit.Keep -> .. | Edit.Set bio -> ..`.
[<RequireQualifiedAccess; CompilationRepresentation(CompilationRepresentationFlags.ModuleSuffix)>]
module Edit =
    /// Keep, or Set with what was given.
    let (|Keep|Set|) (edit: Edit<'T>) = if edit.IsGiven then Set edit.Value else Keep

    /// What was given, or `current` when the field was left out.
    let orKeep (current: 'T) (edit: Edit<'T>) = if edit.IsGiven then edit.Value else current

    /// The field left out.
    let keep<'T> : Edit<'T> = Edit<'T>.Keep

    /// The field given, as `value`.
    let set (value: 'T) : Edit<'T> = Edit<'T>.Set value

    /// What was given, made by `f`; Keep stays Keep.
    let map (f: 'T -> 'U) (edit: Edit<'T>) : Edit<'U> =
        if edit.IsGiven then Edit<'U>.Set(f edit.Value) else Edit<'U>.Keep

/// An Edit's JSON: a property the JSON leaves out is never read, so it stays
/// Keep, the default; null and a value are Set. The seam puts it on each Edit
/// of a request as [JsonConverter(typeof(EditJson<T>))], a closed type, so a
/// source-generated context makes it with `new` (natively too); 'T's own JSON
/// comes from the options' resolver.
type EditJson<'T>() =
    inherit JsonConverter<Edit<'T>>()

    override _.HandleNull = true

    override _.Read(reader: byref<Utf8JsonReader>, _: Type, options: JsonSerializerOptions) : Edit<'T> =
        if reader.TokenType = JsonTokenType.Null then
            Edit<'T>.Set(Unchecked.defaultof<'T>)
        else
            let info = options.GetTypeInfo(typeof<'T>) :?> JsonTypeInfo<'T>
            Edit<'T>.Set(JsonSerializer.Deserialize(&reader, info))

    override _.Write(writer: Utf8JsonWriter, edit: Edit<'T>, options: JsonSerializerOptions) =
        if edit.IsGiven then
            let info = options.GetTypeInfo(typeof<'T>) :?> JsonTypeInfo<'T>
            JsonSerializer.Serialize(writer, edit.Value, info)
        else
            writer.WriteNullValue()
